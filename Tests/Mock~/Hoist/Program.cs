using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

// U# keeps one set of locals and arguments for each method: they become fields here.
class P
{
  static int Main(string[] a)
  {
    string stubs = a[0], src = a[1], dst = a[2];
    var po = new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: new[] { "COMPILER_UDONSHARP" });
    var trees = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories).Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), po, f)).ToList();
    var st = CSharpSyntaxTree.ParseText(File.ReadAllText(stubs), new CSharpParseOptions(LanguageVersion.Latest), stubs);
    trees = trees.Select(t => CSharpSyntaxTree.ParseText(t.GetText(), new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: new[] { "COMPILER_UDONSHARP" }), t.FilePath)).ToList();
    var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(';').Where(x => !x.Contains("CodeAnalysis")).Select(x => MetadataReference.CreateFromFile(x));
    var comp = CSharpCompilation.Create("x", trees.Append(st), refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    var errs = comp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
    foreach (var e in errs.Take(60))
      Console.WriteLine(e);
    if (errs.Count > 0)
      return 1;
    if (Directory.Exists(dst))
      Directory.Delete(dst, true);
    Directory.CreateDirectory(dst);
    var ub = comp.GetTypeByMetadataName("UdonSharp.UdonSharpBehaviour");
    int n = 0;
    foreach (var t in trees)
    {
      var rw = new R(comp.GetSemanticModel(t), ub);
      var root = rw.Visit(t.GetRoot());
      n += rw.Count;
      File.WriteAllText(Path.Combine(dst, Path.GetFileName(t.FilePath)), root.NormalizeWhitespace().ToFullString());
    }

    Console.WriteLine("hoisted " + n);
    return 0;
  }
}

class R : CSharpSyntaxRewriter
{
  SemanticModel m;
  INamedTypeSymbol ub;
  public int Count;
  Dictionary<ISymbol, string> map = new(SymbolEqualityComparer.Default);
  List<MemberDeclarationSyntax> fields;
  static int id;
  public R(SemanticModel m, INamedTypeSymbol ub)
  {
    this.m = m;
    this.ub = ub;
  }

  static bool Is(INamedTypeSymbol t, INamedTypeSymbol b)
  {
    for (; t != null; t = t.BaseType)
      if (SymbolEqualityComparer.Default.Equals(t, b))
        return true;
    return false;
  }

  static string N(ITypeSymbol t) => t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
  public override SyntaxNode VisitClassDeclaration(ClassDeclarationSyntax n)
  {
    if (!Is(m.GetDeclaredSymbol(n), ub))
      return n;
    fields = new();
    var r = (ClassDeclarationSyntax)base.VisitClassDeclaration(n);
    return r.AddMembers(fields.ToArray());
  }

  string F(ISymbol s, ITypeSymbol t)
  {
    if (map.TryGetValue(s, out var f))
      return f;
    f = "__h" + (++id) + "_" + s.Name;
    map[s] = f;
    Count++;
    fields.Add(ParseMemberDeclaration("private " + N(t) + " " + f + ";"));
    return f;
  }

  BlockSyntax Body(BlockSyntax b, IMethodSymbol ms)
  {
    if (ms.IsStatic)
      return b;
    var pre = new List<StatementSyntax>();
    foreach (var p in ms.Parameters)
    {
      if (p.RefKind != RefKind.None)
        continue;
      var f = F(p, p.Type);
      pre.Add(ParseStatement(f + " = " + p.Name + ";"));
    }

    var nb = (BlockSyntax)Visit(b);
    return nb.WithStatements(nb.Statements.InsertRange(0, pre));
  }

  public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax n) => n.Body == null ? n : n.WithBody(Body(n.Body, m.GetDeclaredSymbol(n)));
  public override SyntaxNode VisitAccessorDeclaration(AccessorDeclarationSyntax n) => n.Body == null ? n : n.WithBody(Body(n.Body, m.GetDeclaredSymbol(n)));
  public override SyntaxNode VisitIdentifierName(IdentifierNameSyntax n)
  {
    var s = m.GetSymbolInfo(n).Symbol;
    return s != null && map.TryGetValue(s, out var f) ? IdentifierName(f) : n;
  }

  ExpressionSyntax As(VariableDeclaratorSyntax v)
  {
    var s = (ILocalSymbol)m.GetDeclaredSymbol(v);
    var f = F(s, s.Type);
    if (v.Initializer == null)
      return null;
    ExpressionSyntax e = (ExpressionSyntax)Visit(v.Initializer.Value);
    if (e is InitializerExpressionSyntax ie)
      e = ParseExpression("new " + N(s.Type) + ie);
    return AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, IdentifierName(f), e);
  }

  public override SyntaxNode VisitLocalDeclarationStatement(LocalDeclarationStatementSyntax n)
  {
    if (n.IsConst)
      return n;
    var l = n.Declaration.Variables.Select(As).Where(x => x != null).Select(x => (StatementSyntax)ExpressionStatement(x)).ToList();
    return l.Count == 0 ? EmptyStatement() : l.Count == 1 ? l[0] : Block(l);
  }

  public override SyntaxNode VisitForStatement(ForStatementSyntax n)
  {
    if (n.Declaration == null)
      return base.VisitForStatement(n);
    var l = n.Declaration.Variables.Select(As).Where(x => x != null).ToArray();
    return n.WithDeclaration(null).WithInitializers(SeparatedList(l)).WithCondition((ExpressionSyntax)Visit(n.Condition)).WithIncrementors(SeparatedList(n.Incrementors.Select(x => (ExpressionSyntax)Visit(x)))).WithStatement((StatementSyntax)Visit(n.Statement));
  }
}
