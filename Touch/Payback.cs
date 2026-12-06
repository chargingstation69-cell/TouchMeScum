// Payback — good touching pays back (Phase 3+ B).
//
//   * While your hands are on her, she enjoys it (Enjoy at least 0.5), she isn't annoyed (Annoy under 0.25) and
//     there was no offence in the last 30 s, a timer runs. After 30 s of that she pays back, at most once a
//     minute and "Rewards for good touching" times a session (default 5, 0 = off):
//       - session Favor +1: GlobalFlags/Happiness, the game's own in-session Favor (its "+Favor" popup shows, and
//         it counts at the end like a tribute's);
//       - her mood goes up (EVENT_PLEASED, as with enjoyment, at full strength);
//       - one time in three her next task is a reward (EventManagement.ForcedReward, the counterpart of the
//         ForcedPunishment offences use). Not in a Grope sesh, where every task already is one.
//   * Stopping (for more than 3 s), or annoying her, runs the timer back down twice as fast; an offence resets it.
//   * Only in a session (where the game's mood and Favor exist).

using HutongGames.PlayMaker;
using UnityEngine;

namespace Touch
{
    static class Payback
    {
        public static int Count;
        static float last = -100f;

        public static void Reset() { Count = 0; last = -100f; }

        public static bool Ready(Settings s)
        {
            int max = Mathf.RoundToInt(s.Paybacks.Value);
            return max > 0 && Count < max && Time.unscaledTime - last >= 60f && GameMood.InSession;
        }

        /// <summary>Pay back now. Returns what she gave, for the log.</summary>
        public static string Pay(Settings s)
        {
            Count++;
            last = Time.unscaledTime;
            var parts = new System.Collections.Generic.List<string>();
            try
            {
                var fav = FsmVariables.GlobalVariables.FindFsmFloat("GlobalFlags/Happiness");
                if (fav != null) { fav.Value += 1f; parts.Add("session Favor +1 (now " + fav.Value.ToString("F0") + ")"); }
            }
            catch { }
            GameMood.Please(1f);
            parts.Add("mood up");
            if (!Permission.GropeSesh && Random.value < 1f / 3f && ForceReward()) parts.Add("her next task is a reward");
            return string.Join(", ", parts.ToArray());
        }

        static bool ForceReward()
        {
            var em = GameObject.Find("Root/GeneralCanvas/EventManager");
            if (em == null) return false;
            foreach (var f in em.GetComponents<PlayMakerFSM>())
                if (f.FsmName == "EventManagement")
                {
                    var v = f.FsmVariables.GetFsmBool("ForcedReward");
                    if (v == null) return false;
                    v.Value = true;
                    return true;
                }
            return false;
        }
    }

    partial class Body
    {
        float goodTime, lastGood = -100f;

        /// <summary>From Feel: count good touching and pay back when it's been long enough.</summary>
        void PaybackStep(float dt, Settings s, bool touching, bool offTouch)
        {
            if (Permission.SinceOffence < 30f) { goodTime = 0f; return; }
            bool bad = offTouch || Annoy >= 0.25f;
            bool good = touching && !bad && Enjoy >= 0.5f;
            float now = Time.unscaledTime;
            if (good) { goodTime += dt; lastGood = now; }
            else if (bad || now - lastGood > 3f) goodTime = Mathf.Max(0f, goodTime - 2f * dt); // a hand lifted for a moment (moving to another spot) doesn't count against it
            if (goodTime > 0f && Time.frameCount % 600 == 0) TouchPlugin.Log.LogInfo(string.Format("Payback timer on {0}: {1:F0} of 30 s good touching.", Go.name, goodTime));
            if (goodTime < 30f || !Payback.Ready(s)) return;
            goodTime = 0f;
            string what = Payback.Pay(s);
            Voice(s, new[] { "ASMRGiggle", "ASMRMmmm", "ASMRKiss" }, 1f, true);
            TouchPlugin.Log.LogInfo(string.Format("Payback {0}/{1} on {2}: she loved that (enjoy {3:F2}): {4}.", Payback.Count, Mathf.RoundToInt(s.Paybacks.Value), Go.name, Enjoy, what));
        }
    }
}
