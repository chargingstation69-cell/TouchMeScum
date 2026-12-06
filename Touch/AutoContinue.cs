// Auto-continue (desktop testing): in a session, presses the game's own "go on" buttons by itself (Ready, Yes,
// Done, OK, Confirm, Continue, Sorry, Thank You, Good, Obey), so a test session runs through its intro and the
// ordinary tasks to the touch scenes without anyone clicking.
//
// Pressing a button the way F1 does: its KeyBindManager sends "Click" to the button and its children, and the
// child Collider FSM tells the EventManager (EVENT_CONFIRM, ...). We send that same "Click" to the button's FSMs.
// Never pressed: Cum/Edge/ImClose (her edge and orgasm flow), Pay (spends), Mercy, Accept (offers), Spin, Bye,
// Uh Oh, Go Faster. Edge tasks end by themselves. In a touch scene it waits 45 s first (the scene is an edge task
// that only ends once its Ready is pressed).
// Off by default: [Debug] "Auto-continue (testing)" in touch.cfg.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Touch
{
    static class AutoContinue
    {
        static readonly HashSet<string> Safe = new HashSet<string>
        {
            "Confirm", "Continue", "Done1", "Done2", "Good", "Obey", "Ok", "Ok2", "Ready", "Ready2",
            "Sorry", "Sorry2", "Thank You", "Thank You2", "Thank You3", "Yes",
        };

        const float ShowFor = 1.5f; // a button is up this long before it's pressed (time to read it, or to look)

        static Transform positives;
        const float EventFor = 45f;
        static float next, seenSince, pressedAt = -10f, eventSince = -1f;
        static string seen;
        static GameObject pressed;

        public static void Update(Settings s)
        {
            if (!s.AutoContinue.Value) return;
            float now = Time.unscaledTime;
            if (now < next) return;
            next = now + 0.25f;
            ReportIndexErrors(now);
            // A touch scene is itself an edge task: it ends only after its Ready is pressed. Leave it 45 s first.
            if (TouchEvents.Active || Permission.NoTouching) // (hands off: time for the test grabs, as offences)
            {
                if (eventSince < 0f) eventSince = now;
                if (now - eventSince < EventFor) { seen = null; return; }
            }
            else eventSince = -1f;
            if (positives == null)
            {
                var g = GameObject.Find("Root/GeneralCanvas/EventManager/Buttons/Positives ------------");
                if (g == null) { next = now + 3f; return; } // not in a session
                positives = g.transform;
            }

            if (OutfitChoice(now)) return;
            if (FeelingQuestion(now)) return;

            Transform pick = null;
            foreach (Transform b in positives)
            {
                if (!b.gameObject.activeInHierarchy || !Safe.Contains(b.name)) continue;
                var cg = b.GetComponent<CanvasGroup>();
                if (cg != null && (!cg.interactable || cg.alpha < 0.9f)) continue;
                pick = b;
                break;
            }
            if (pick == null) { seen = null; Stalled(now); return; }
            if (pick.name != seen) { seen = pick.name; seenSince = now; return; }
            if (now - seenSince < ShowFor) return;
            if (pick.gameObject == pressed && now - pressedAt < 4f) return; // still fading out from the last press

            int n = 0;
            foreach (var f in pick.GetComponentsInChildren<PlayMakerFSM>())
            {
                if (f.FsmName == "KeyBindManager" || f.FsmName == "LockManager") continue;
                f.SendEvent("Click");
                n++;
            }
            pressed = pick.gameObject; pressedAt = now; seen = null; lastAction = now;
            TouchPlugin.Log.LogInfo(string.Format("Auto-continue: pressed {0} ({1} FSMs).", pick.name, n));
        }

        static Transform choice1;
        static float choiceSeen = -1f;
        static bool choicePicked;

        /// <summary>
        /// The new-outfit question at the start of a session ("Love it!" / "Meh..."): pick "Love it!" (Confirm is
        /// then pressed like any other button). Only when the first choice says "Love it", never another choice.
        /// </summary>
        static bool OutfitChoice(float now)
        {
            if (choice1 == null)
            {
                var g = GameObject.Find("Root/GeneralCanvas/EventManager/ChoiceUI/Choice1");
                if (g == null) return false;
                choice1 = g.transform;
            }
            if (!choice1.gameObject.activeInHierarchy) { choiceSeen = -1f; choicePicked = false; return false; }
            if (choicePicked) return false; // picked: now Confirm gets pressed like any other button
            if (choiceSeen < 0f) { choiceSeen = now; return true; }
            if (now - choiceSeen < ShowFor) return true;
            if (Label(choice1).IndexOf("Love it", StringComparison.OrdinalIgnoreCase) < 0) return false;
            var col = choice1.Find("Collider");
            if (col == null) return false;
            foreach (var f in col.GetComponents<PlayMakerFSM>()) f.SendEvent("Click");
            choicePicked = true; lastAction = now;
            TouchPlugin.Log.LogInfo("Auto-continue: picked \"Love it!\" for her new outfit.");
            return true;
        }

        // --- "<her name> would like to know how you're feeling." ---------------------------------------------------
        // A check-in between tasks, answered on the round button wheel: its top button reads "Good" then (it's the
        // Edge button at other times, so it's only pressed while this question is on screen).
        static readonly string[] FeelingPhrases = { "feeling", "how your day" }; // the wording varies ("how her little ... is feeling")
        static Transform canvas, wheel;
        static bool goodMissingLogged;

        /// <summary>The Collider of the visible button labelled "Good" on the round wheel (NewButtons), or null.</summary>
        static Transform GoodButton()
        {
            if (wheel == null) { var g = GameObject.Find("Root/GeneralCanvas/EventManager/NewButtons"); if (g == null) return null; wheel = g.transform; }
            foreach (var c in wheel.GetComponentsInChildren<Component>(false))
            {
                if (c == null || c.GetType().Name.IndexOf("Text", StringComparison.Ordinal) < 0) continue;
                var t = TextOf(c);
                if (t == null || t.Trim() != "Good" || !Visible(c.transform)) continue;
                for (var a = c.transform; a != null && a != wheel; a = a.parent)
                {
                    var col = a.Find("Collider");
                    if (col != null && col.gameObject.activeInHierarchy && col.GetComponent<PlayMakerFSM>() != null) return col;
                }
            }
            return null;
        }
        static float feelingSeen = -1f, feelingPressed = -10f, nextTextScan;
        static string questionPath;

        static bool FeelingQuestion(float now)
        {
            if (now < nextTextScan) return feelingSeen >= 0f;
            nextTextScan = now + 1f;
            if (canvas == null) { var g = GameObject.Find("Root/GeneralCanvas"); if (g == null) return false; canvas = g.transform; }
            Component q = null;
            foreach (var c in canvas.GetComponentsInChildren<Component>(false))
            {
                if (c == null || c.GetType().Name.IndexOf("Text", StringComparison.Ordinal) < 0) continue;
                var t = TextOf(c);
                if (t == null) continue;
                foreach (var ph in FeelingPhrases)
                    if (t.IndexOf(ph, StringComparison.OrdinalIgnoreCase) >= 0) { q = c; break; }
                if (q != null) break;
            }
            // ...and only with "Good" on the wheel (a task text can say "feeling" too).
            if (q == null || !Visible(q.transform) || GoodButton() == null) { feelingSeen = -1f; return false; }
            if (feelingSeen < 0f)
            {
                feelingSeen = now;
                var path = Path(q.transform);
                if (path != questionPath) { questionPath = path; TouchPlugin.Log.LogInfo("Auto-continue: feeling question on screen (" + path + ")."); }
                return true;
            }
            if (now - feelingSeen < ShowFor || now - feelingPressed < 5f) return true;
            var col = GoodButton();
            if (col == null)
            {
                if (!goodMissingLogged) { goodMissingLogged = true; TouchPlugin.Log.LogWarning("Auto-continue: no active \"Good\" button with a Collider found on the wheel."); }
                return true;
            }
            foreach (var f in col.GetComponents<PlayMakerFSM>()) f.SendEvent("Click");
            feelingPressed = now; lastAction = now;
            TouchPlugin.Log.LogInfo("Auto-continue: answered the feeling question with \"Good\" (" + Path(col) + ").");
            return true;
        }

        static bool Visible(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                var cg = t.GetComponent<CanvasGroup>();
                if (cg != null && cg.alpha < 0.5f) return false;
            }
            return true;
        }

        static string Path(Transform t)
        {
            var s = t.name;
            for (t = t.parent; t != null; t = t.parent) s = t.name + "/" + s;
            return s;
        }

        internal static string TextOf(Component c)
        {
            try
            {
                var p = c.GetType().GetProperty("text", typeof(string));
                return p != null ? p.GetValue(c, null) as string : null;
            }
            catch (System.Reflection.AmbiguousMatchException) { return null; }
        }

        // --- Stalls: when nothing has been pressed for 60 s, list what's on screen once (to teach this file more) ---
        static float lastAction = -1f;
        static bool stallLogged;

        static void Stalled(float now)
        {
            if (lastAction < 0f) lastAction = now;
            if (now - lastAction < 60f) { stallLogged = false; return; }
            if (stallLogged || canvas == null) return;
            stallLogged = true;
            var sb = new System.Text.StringBuilder("Auto-continue: nothing to press for 60 s. Text on screen:");
            int n = 0;
            foreach (var c in canvas.GetComponentsInChildren<Component>(false))
            {
                if (c == null || c.GetType().Name.IndexOf("Text", StringComparison.Ordinal) < 0 || !Visible(c.transform)) continue;
                var t = TextOf(c);
                if (string.IsNullOrEmpty(t) || t.Trim().Length == 0) continue;
                t = t.Replace("\n", " ").Trim();
                if (t.Length > 80) t = t.Substring(0, 80) + "...";
                sb.Append("\n  ").Append(Path(c.transform)).Append(": ").Append(t);
                if (++n >= 40) break;
            }
            TouchPlugin.Log.LogInfo(sb.ToString());
        }

        // --- The game logs "Index was out of range" (a caught exception's message) at Info level with no stack. ---
        // Unity's own stack is empty in this build, so a prefix on Debug.Log takes the managed stack (first 3).

        public static void Install(HarmonyLib.Harmony h)
        {
            var m = typeof(Debug).GetMethod("Log", new[] { typeof(object) });
            h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(AutoContinue).GetMethod("LogPrefix", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)));
        }

        static readonly Dictionary<string, int> indexPlaces = new Dictionary<string, int>();
        static int indexTotal, indexReported;
        static float nextIndexReport;

        /// <summary>Once a minute, if there were new ones: how many index errors each place logged so far.</summary>
        static void ReportIndexErrors(float now)
        {
            if (now < nextIndexReport) return;
            nextIndexReport = now + 60f;
            if (indexTotal == indexReported) return;
            indexReported = indexTotal;
            var sb = new System.Text.StringBuilder("Index errors so far: " + indexTotal + " (scene " + (TouchEvents.ActiveName ?? "none") + ")");
            foreach (var kv in indexPlaces) sb.Append("\n  ").Append(kv.Value).Append(" x ").Append(kv.Key);
            TouchPlugin.Log.LogInfo(sb.ToString());
        }

        static void LogPrefix(object message)
        {
            var s = message as string;
            if (s == null || !s.StartsWith("Index was out of range", StringComparison.Ordinal)) return;
            indexTotal++;
            try
            {
                var fsm = HutongGames.PlayMaker.FsmExecutionStack.ExecutingFsm;
                var state = HutongGames.PlayMaker.FsmExecutionStack.ExecutingState;
                var action = HutongGames.PlayMaker.FsmExecutionStack.ExecutingAction;
                string where = fsm == null ? "(no FSM running)" :
                    (fsm.GameObject != null ? Path(fsm.GameObject.transform) : fsm.OwnerName) + " : " + fsm.Name + " : " + (state != null ? state.Name : "?");
                int n;
                indexPlaces.TryGetValue(where, out n);
                indexPlaces[where] = n + 1;
                if (n > 0 || indexPlaces.Count > 20) return;
                var sb = new System.Text.StringBuilder("Index error in " + where);
                if (action != null)
                {
                    sb.Append(" : ").Append(action.GetType().Name);
                    foreach (var f in action.GetType().GetFields())
                    {
                        var v = f.GetValue(action);
                        if (v is HutongGames.PlayMaker.NamedVariable || v is string || v is int)
                            sb.Append(" ").Append(f.Name).Append("=").Append(v is HutongGames.PlayMaker.NamedVariable ? Describe((HutongGames.PlayMaker.NamedVariable)v) : v.ToString());
                    }
                }
                TouchPlugin.Log.LogInfo(sb.ToString());
            }
            catch (Exception e) { TouchPlugin.Log.LogInfo("Index error (couldn't tell where: " + e.Message + ")"); }
        }

        static string Describe(HutongGames.PlayMaker.NamedVariable v)
        {
            object raw = null;
            try { raw = v.RawValue; } catch { }
            return (string.IsNullOrEmpty(v.Name) ? "" : "$" + v.Name + ":") + (raw == null ? "null" : raw is UnityEngine.Object ? ((UnityEngine.Object)raw).name : raw.ToString());
        }

        /// <summary>All the text shown under t (TextMeshPro or UI Text), read without referencing either.</summary>
        static string Label(Transform t)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in t.GetComponentsInChildren<Component>(false))
            {
                if (c == null || c.GetType().Name.IndexOf("Text", StringComparison.Ordinal) < 0) continue;
                try
                {
                    var p = c.GetType().GetProperty("text", typeof(string));
                    if (p != null) { var s = p.GetValue(c, null) as string; if (s != null) sb.Append(s).Append(' '); }
                }
                catch (System.Reflection.AmbiguousMatchException) { }
            }
            return sb.ToString();
        }
    }
}
