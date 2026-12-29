using System.Collections.Generic;
using System.Linq;
using Yamadev.YamaStream;

// What Controller.Placement.cs keeps to at any time (table 13 of the plan), looked at on every client after every
// frame. A rule that needs a whole scene to be seen has one in Scenes.cs instead.
public class Rules
{
  readonly World w;
  readonly Dictionary<int, (EndNews news, int playback)> last = new();

  public Rules(World w)
  {
    this.w = w;
    w.stepped = () =>
    {
      foreach (var c in w.clients)
        if (!c.gone)
          c.In(() => Check(c, (Controller)c.all.First(x => x is Controller)));
    };
  }

  void Check(Client c, Controller k)
  {
    float at = (float)k.Get("_placeAt"), settle = (float)k.Get("_settleAt");
    bool held = (bool)k.Get("_moveHeld"), ended = k.ActiveHandler.AtEnd, booked = at > 0 && !(bool)k.Get("_placeHeld");
    var now = (EndNews)k.Get("_endNews");
    int playback = (int)k.Get("_playbackNotice");
    last.TryGetValue(c.id, out var before);
    last[c.id] = (now, playback);

    // An end that was held is kept while its track loads again: over a minute after that load.
    bool kept = (bool)k.Get("_overUnlessReady");
    if (k.Stopped || k.IsLoading)
      Fail(3, at > 0 || held || ended || (!kept && (settle > 0 || now != EndNews.None)), "something waits for a video that is gone");
    Fail(6, kept && k.IsLoading && k.ActiveHandler is BaseVideoPlayerHandler h && !(bool)h.Get("_waiting") && now == EndNews.Held && settle == 0 && k.SyncedState == PlayerState.Playing, "nothing will settle the end that is kept");
    Fail(6, now == EndNews.Held && ended && !kept && k.ActiveHandler.OtherUnanswered && !RepeatUtils.IsOn(k.Repeat), "nothing keeps the end for a load that is not answered");
    Fail(6, kept && !k.Stopped && !k.IsLoading && !ended, "an end is kept for a video that is not at its end");
    // Paused or about to start, whoever plays on asks once more.
    Fail(6, now == EndNews.Held && ended && !booked && settle == 0 && !SectionLooks() && k.SyncedState == PlayerState.Playing, "nothing will settle the end that is held");
    Fail(7, at > 0 && !Due("_PlaceWaitingVideo", at), "nothing will place the video that waits");
    Fail(7, settle > 0 && !Due("_SettleWaitingEnd", settle), "nothing will settle the end at its time");
    Fail(8, held && at == 0, "nothing will make the move that is held");
    Fail(8, held && ended, "a move is held for a video that has ended");
    Fail(9, before == (EndNews.Told, playback) && now == EndNews.Held, "the end is held again after it was told");

    // A section that repeats goes back from there with its next round.
    bool SectionLooks() => RepeatUtils.IsOn(k.Repeat) && (float)k.Get("_sectionCheckAt") > 0 && Due("_CheckRepeat", (float)k.Get("_sectionCheckAt"));
    bool Due(string name, float time) => c.delayed.Any(x => x.b == k && x.ev == name && x.t < time + .1);
    void Fail(int rule, bool broken, string what)
    {
      if (broken) w.errors.Add($"RULE {rule}: {what} (c{c.id}, {w.now - 100:0.00})");
    }
  }
}
