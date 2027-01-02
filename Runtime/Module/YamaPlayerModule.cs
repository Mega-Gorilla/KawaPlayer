using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  [RequireComponent(typeof(YamaPlayerModuleDefinition))]
  public abstract class YamaPlayerModule : YamaPlayerListener
  {
    [SerializeField, HideInInspector] protected Controller _controller;

    protected virtual bool IsSyncedModule => false;

    public virtual void Start()
    {
      if (!Utilities.IsValid(_controller))
      {
        PrintError($"Controller is not set in module {gameObject.name}");
        return;
      }
      _controller.AddListener(this);
    }

    // A synced module has the owner that the Controller has, and like it takes
    // and sends nothing in local mode.
    public override void TakeOwnership()
    {
      bool withController = IsSyncedModule && Utilities.IsValid(_controller);
      if (withController && _controller.IsLocal) return;
      base.TakeOwnership();
      if (withController) _controller.TakeOwnership();
    }

    protected void Share()
    {
      if (!_controller.IsLocal) RequestSerialization();
    }

    public override void AfterOwnerChanged()
    {
      if (IsSyncedModule && Utilities.IsValid(_controller) && Networking.IsOwner(_controller.gameObject))
      {
        TakeOwnership();
      }
    }
  }
}