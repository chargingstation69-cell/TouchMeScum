// Touch events — reward tasks where she offers herself to your hands.
//
//   * Five rows are added to the game's timed task list ("Tasklist - Timed New") when a session reads it, as
//     rewards like the game's own (BouncyReward, WorshipKissButt...): she plays one of the game's close-up poses
//     (breast worship, boob smother, bending over, bouncing, butt worship) and the task text says she lets you touch.
//   * While one of them is her current task, she allows Hands-on whatever was asked with Favor, comes closer to
//     you (her chest, or her hips for the butt one, to arm's reach) and makes ASMR sounds by your ears: the game's
//     own recordings from its ASMR player (moans, mmm, giggles, kisses, gasps, breathing), more when you touch her.
//   * Grope sesh (a Request Favors row, see Permission): that session the game's other rewards get weight 0, the
//     touch events are added to the regular task list too, and EventManagement.ForcedReward is kept on, so every
//     task (after the game's intro) is one of them. Which ones is the contract's say (OwnedKinks): the rows don't
//     require their kinks of the game, because a session only draws a random few of the contract's kinks
//     (GlobalFlags/Kinks), which left one or two scenes. TouchSmother is left out: her chest covers the view.
//   * Body-part worship (Grope sesh only): one task per worship kink the contract has ticked (Feet, Armpit, Butt,
//     Breast, Belly, Thigh, Crotch Worship; the game checks EventRequiredFeatures), in the game's worship poses,
//     "kiss/lick her ... while your hands roam over her". Touching is allowed as in the touch events; she stays in
//     the game's pose. They replace the game's own feet/armpit/butt worship rows, which get weight 0 there.
//   * Hands off: the game's default punishment (timed ID1 DefaultPunishment, pose Animate_Angry) sometimes orders
//     you to "keep your hands off" her. While that's on screen, Permission.NoTouching makes any touch an offence.
//     TouchSquat uses the same pose, as a reward where she lets you touch her instead.
//   * The rows go in through PlayMaker's ReadTextAsset, after TaskOverrides (so they're added to an edited list too).
//     Turning "Touch events" off takes them out from the next session on.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Touch
{
    static class TouchEvents
    {
        class Ev
        {
            public string Name, Phrase, Scenes, Features, Text;
            public bool Hips;        // come close with her hips (butt), not her chest
            public bool Placed;      // the game already puts her against you (NoIK scenes): don't move her
            public string[] Sounds;  // ASMR groups, repeated for weight
            public bool Worship;     // Grope sesh only: a body-part worship task (needs its kink ticked in the contract)
            public string Kink = "60"; // EventKink, as the game's own worship rows
            public string Toggle;    // its contract kink (Contract.Items), required when Contract checkboxes is on
            public bool NotGrope;    // left out of a Grope sesh
        }

        const string Prefix = "[PREAMBLE/DOMNAME] [INTERACTREWARD] ", WorshipPrefix = "[PREAMBLE] ", Roam = " while your hands roam over her";
        static readonly string[] WorshipSounds = { "ASMRKiss", "ASMRKiss", "ASMRLick", "ASMRMmmm", "ASMRMmmm", "Hmmmmm", "ASMRGiggle", "MuffledMoan" };
        static readonly Ev[] Events =
        {
            new Ev { Name = "TouchBreasts", Toggle = Contract.Breasts, Phrase = "lets you touch her breasts", Text = "while she lets you touch her breasts",
                Scenes = "Special_Animate_SexyPose[BreastWorship], Special_Animate_SexyPose[BreastWorship2]",
                Sounds = new[] { "ASMRMmmm", "ASMRMmmm", "ASMRMmmm", "MuffledMoan", "MuffledMoan", "Hmmmmm", "Hmmmmm", "ASMRGiggle", "ASMRKiss", "Uhhh", "ASMRGasp" } },
            // Not in a Grope sesh: her chest covers the whole view and there's nothing to reach (user, 2026-12-06).
            new Ev { Name = "TouchSmother", Toggle = Contract.Smother, Phrase = "breasts pressed to your face", Text = "with her breasts pressed to your face and your hands on them",
                Scenes = "Special_NoIK_BoobSmother", Features = "Smothering", Placed = true, NotGrope = true,
                Sounds = new[] { "SMOTHERAUDIO/ASMRMmmm", "SMOTHERAUDIO/ASMRMmmm", "SMOTHERAUDIO/ASMRGiggle", "SMOTHERAUDIO/ASMRGasp", "MuffledMoan", "ASMRMmmm", "Hmmmmm" } },
            new Ev { Name = "TouchBendOver", Toggle = Contract.BendOver, Phrase = "bends over and lets you get your hands on her", Text = "while she bends over and lets you get your hands on her",
                Scenes = "Special_Animate_BendFront, Special_Animate_BendFrontStraight",
                Sounds = new[] { "ASMRGiggle", "ASMRGiggle", "ASMRMmmm", "ASMRMmmm", "Hmmmmm", "Hmmmmm", "Shh", "ASMRKiss", "MuffledMoan" } },
            new Ev { Name = "TouchBouncy", Toggle = Contract.Bouncy, Phrase = "bounces her breasts in your hands", Text = "while she bounces her breasts in your hands",
                Scenes = "Special_NoIK_Bouncy", Placed = true,
                Sounds = new[] { "ASMRGiggle", "ASMRGiggle", "ASMRGiggle", "ASMRMmmm", "ASMRMmmm", "Uhhh", "MuffledMoan" } },
            new Ev { Name = "TouchButt", Toggle = Contract.Butt, Phrase = "lets you grab her butt", Text = "while she lets you grab her butt", Hips = true,
                Scenes = "Special_Animate_Concern[ButtWorship]",
                Sounds = new[] { "ASMRGiggle", "ASMRGiggle", "Hmmmmm", "Hmmmmm", "ASMRMmmm", "ASMRMmmm", "Uhhh", "ASMRKiss" } },
            // The default punishment's squat pose (Animate_Angry), as a reward.
            new Ev { Name = "TouchSquat", Toggle = Contract.Squat, Phrase = "squats over you", Text = "while she squats over you and lets you put your hands on her", Hips = true,
                Scenes = "Special_Animate_Angry",
                Sounds = new[] { "ASMRGiggle", "ASMRGiggle", "ASMRMmmm", "ASMRMmmm", "Hmmmmm", "Hmmmmm", "Shh", "MuffledMoan", "ASMRKiss" } },
            // Body-part worship (Grope sesh only), one per worship kink in the contract, in the game's worship poses.
            // The game's own feet / armpit / butt worship rows get weight 0 in a Grope sesh like its other rewards;
            // these replace them, with touching allowed.
            Worship("WorshipTouchFeet", "her feet", "Feet", "Special_Animate_Concern, Special_NoIK_Stomp1"),
            Worship("WorshipTouchArmpit", "her armpits", "Armpit", "Special_Animate_BackHandsOver"),
            Worship("WorshipTouchButt", "her butt", "Butt Worship", "Special_Animate_Concern[ButtWorship]", "40"),
            Worship("WorshipTouchBreasts", "her breasts", "Breast Worship", "Special_Animate_SexyPose[BreastWorship], Special_Animate_SexyPose[BreastWorship2]"),
            Worship("WorshipTouchBelly", "her belly", "Belly Worship", "Special_Animate_GetDown[BellyWorship]"),
            Worship("WorshipTouchThighs", "her thighs", "Thigh Worship", "Special_NoIK_Stomp[ThighWorship]"),
            Worship("WorshipTouchCrotch", "her crotch", "Crotch Worship", "Special_Animate_Yandere[CrotchWorship]"),
        };

        /// <summary>Testing: "Only touch event" is a name, or names with commas, each may end in * (WorshipTouch*).</summary>
        static bool OnlyMatches(string only, string name)
        {
            foreach (var part in only.Split(','))
            {
                var p = part.Trim();
                if (p.Length == 0) continue;
                if (p.EndsWith("*") ? name.StartsWith(p.TrimEnd('*'), StringComparison.OrdinalIgnoreCase) : string.Equals(p, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static Ev Worship(string name, string part, string kink, string scenes, string kinkLevel = "60")
        {
            // The phrase (what Check looks for in the task text) has "hands roam" in it, which the game's own worship
            // rows ("kiss her feet") don't.
            return new Ev { Name = name, Phrase = part + Roam, Text = "#V1#kiss_lick#V1# " + part + Roam, Features = kink, Scenes = scenes,
                Placed = true, Worship = true, Kink = kinkLevel, Sounds = WorshipSounds, Toggle = Contract.Worship };
        }

        static Settings S;
        static Ev active;
        static float activeSince, nextCheck;
        static PlayMakerFSM em;

        public static bool Active { get { return active != null; } }
        /// <summary>The running touch scene's name (TouchBouncy...), or null.</summary>
        public static string ActiveName { get { return active != null ? active.Name : null; } }

        public static void Install(Settings s, HarmonyLib.Harmony h)
        {
            S = s;
            h.Patch(HarmonyLib.AccessTools.Method(typeof(ReadTextAsset), "OnEnter"),
                postfix: new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(TouchEvents), "ReadTextPostfix")));
            SceneManager.sceneUnloaded += scene => { if (scene.name == "SessionScene") { End("session over"); Asmr.Forget(); girl = null; applied = false; offset = Vector3.zero; } em = null; shownText = null; eventCanvas = null; };
        }

        // --- Task rows ---------------------------------------------------------------------------------------------

        const string TimedList = "Tasklist - Timed New", PrimaryList = "Tasklist - Primary New";

        static void ReadTextPostfix(ReadTextAsset __instance)
        {
            try
            {
                if (S == null || !S.TouchEvents.Value || __instance.textAsset == null) return;
                string listName = __instance.textAsset.name;
                bool timed = listName == TimedList;
                if (!timed && listName != PrimaryList) return;
                bool grope = Permission.GropeBought();
                bool test = S.PunishTest.Value && S.AutoContinue.Value;
                if (!timed && !grope && !test) return;
                var text = __instance.content.Value;
                if (string.IsNullOrEmpty(text)) return;
                string nl = text.Contains("\r\n") ? "\r\n" : "\n";
                if (test)
                {
                    int quieted;
                    string was = text;
                    text = OnlyDefaultPunishment(text, nl, out quieted);
                    if (text != was)
                    {
                        __instance.content.Value = text;
                        TouchPlugin.Log.LogInfo("Touch: punishment test: " + listName + ": " + quieted + " other punishments set to weight 0" + (timed ? ", DefaultPunishment always says 'keep your hands off'." : "."));
                    }
                }
                if ((!timed && !grope) || text.Contains("," + Events[0].Name + ",")) return;
                int quiet = 0;
                // Grope sesh: the contract decides which scenes come up, not the session's random draw of kinks.
                var owned = grope ? Contract.OwnedKinks() : null;
                // The game's other rewards only go if one of ours can come up.
                string none = grope ? NoneUsable(owned) : null;
                if (none != null) TouchPlugin.Log.LogWarning("Touch: Grope sesh, but " + none + "; the game's own rewards stay in.");
                if (grope && none == null) text = OnlyOurRewards(text, nl, out quiet);
                // Numbered on from the list's last ID (the game may look rows up by number).
                int max = 0;
                foreach (Match m in Regex.Matches(text, @"(?m)^ID(\d+),")) max = Math.Max(max, int.Parse(m.Groups[1].Value));
                var sb = new StringBuilder(text.TrimEnd('\r', '\n'));
                int weight = grope ? 10 : Mathf.Clamp(Mathf.RoundToInt(S.EventWeight.Value), 1, 20);
                var ids = new List<string>();
                foreach (var e in Events)
                {
                    if (e.Worship && !grope) continue; // normal sessions keep the game's own worship tasks
                    string id = "ID" + (++max);
                    string only = (S.OnlyEvent.Value ?? "").Trim();
                    string skip = grope ? GropeSkip(e, owned) : null;
                    string w = skip != null || (only.Length > 0 && !OnlyMatches(only, e.Name)) ? "0" : weight.ToString();
                    ids.Add(id + " " + e.Name + (skip != null ? " (weight 0: " + skip + ")" : w == "0" ? " (weight 0: testing)" : ""));
                    // EventID,EventNames,EventRequiredFeatures,EventText,EventPreRequirements,EventMultiplier,EventPossibleScenes,EventForcedEmotion,
                    // EventClothed,EventRewardPunishment,EventAppliedModifiers,EventIncompatibleModifiers,EventRequiredModifiers,EventToggleDiff,EventKink,
                    // then timed: EventIncompatibleLayers,EventCountedPossible; primary: EventTags
                    // In a Grope sesh no kink is required of the game (GropeSkip has already checked the contract): the
                    // session draws only a random few of the contract's kinks, which left one or two scenes.
                    string features = grope ? "" : Features(e);
                    var row = e.Worship
                        // As the game's own worship rows: mouth busy, its kink level, the oral/service layers.
                        ? new List<string> { id, e.Name, Csv(features), Csv(WorshipPrefix + e.Text), "", weight.ToString(), Csv(e.Scenes), "",
                            "No", "Reward", "", "MouthBusy", "", "", e.Kink }
                        : new List<string> { id, e.Name, Csv(features), Csv(Prefix + e.Text), "", weight.ToString(), Csv(e.Scenes), "",
                            "No", "Reward", "", "", "", "", "0" };
                    row[5] = w;
                    if (timed) { row.Add(e.Worship ? "Oral, Service" : "All"); row.Add(""); } else row.Add("TaskEvent");
                    sb.Append(nl).Append(string.Join(",", row.ToArray()));
                }
                sb.Append(nl);
                __instance.content.Value = sb.ToString();
                TouchPlugin.Log.LogInfo("Touch events: added " + string.Join(", ", ids.ToArray()) + " to the " + (timed ? "timed" : "regular") + " task list (rewards, weight " + weight + ")"
                    + (grope ? "; Grope sesh: " + quiet + " other rewards set to weight 0" : "") + ".");
            }
            catch (Exception e) { TouchPlugin.Log.LogError("Touch events: couldn't add the task rows: " + e); }
        }

        /// <summary>EventRequiredFeatures: the event's own, plus its contract kink.</summary>
        static string Features(Ev e)
        {
            var f = new List<string>();
            if (!string.IsNullOrEmpty(e.Features)) f.Add(e.Features);
            if (Contract.On && e.Toggle != null) f.Add(e.Toggle);
            return string.Join(", ", f.ToArray());
        }

        /// <summary>Grope sesh: why this event can't come up (left out, or not ticked in the contract), or null if it can.
        /// The contract (OwnedKinks) decides, not the session's random draw of kinks.</summary>
        static string GropeSkip(Ev e, List<string> owned)
        {
            if (e.NotGrope) return "not in a Grope sesh";
            if (owned == null || owned.Count == 0) return null; // can't tell
            if (Contract.On && e.Toggle != null && !owned.Contains(e.Toggle)) return "unticked in the contract";
            if (e.Worship && !string.IsNullOrEmpty(e.Features) && !owned.Contains(e.Features)) return e.Features + " unticked in the contract";
            return null;
        }

        /// <summary>Grope sesh: why none of the touch events can come up, or null if one can.</summary>
        static string NoneUsable(List<string> owned)
        {
            if (Events.Any(e => GropeSkip(e, owned) == null)) return null;
            return "no touch scene is ticked in the contract";
        }

        /// <summary>Punishment test: every punishment but DefaultPunishment gets weight 0, and its text is the hands-off one.</summary>
        static string OnlyDefaultPunishment(string text, string nl, out int quiet)
        {
            quiet = 0;
            var lines = text.Split(new[] { nl }, StringSplitOptions.None);
            if (lines.Length < 2) return text;
            var head = Fields(lines[0]);
            int mult = head.IndexOf("EventMultiplier"), kind = head.IndexOf("EventRewardPunishment"), name = head.IndexOf("EventNames"), txt = head.IndexOf("EventText");
            if (mult < 0 || kind < 0 || name < 0 || txt < 0) return text;
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                var f = Fields(lines[i]);
                if (f.Count <= Math.Max(Math.Max(mult, kind), Math.Max(name, txt)) || !string.Equals(f[kind].Trim(), "Punishment", StringComparison.OrdinalIgnoreCase)) continue;
                if (f[name].Trim() == "DefaultPunishment") f[txt] = "[SUCCUNAME] #V1#orders you to_commands you to_demands you#V1# keep your hands off";
                else if (f[mult].Trim() != "0") { f[mult] = "0"; quiet++; }
                else continue;
                lines[i] = string.Join(",", f.Select(Csv).ToArray());
            }
            return string.Join(nl, lines);
        }

        static string Csv(string v) { return v.IndexOfAny(new[] { ',', '"' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v; }

        /// <summary>Grope sesh: every other reward row gets weight (EventMultiplier) 0, as the game's own unused rows have.</summary>
        static string OnlyOurRewards(string text, string nl, out int quiet)
        {
            quiet = 0;
            var lines = text.Split(new[] { nl }, StringSplitOptions.None);
            if (lines.Length < 2) return text;
            var head = Fields(lines[0]);
            int mult = head.IndexOf("EventMultiplier"), kind = head.IndexOf("EventRewardPunishment");
            if (mult < 0 || kind < 0) return text;
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                var f = Fields(lines[i]);
                if (f.Count <= Math.Max(mult, kind) || !string.Equals(f[kind].Trim(), "Reward", StringComparison.OrdinalIgnoreCase) || f[mult].Trim() == "0") continue;
                f[mult] = "0";
                lines[i] = string.Join(",", f.Select(Csv).ToArray());
                quiet++;
            }
            return string.Join(nl, lines);
        }

        /// <summary>One CSV line's fields (double quotes around fields with commas, "" for a quote).</summary>
        static List<string> Fields(string line)
        {
            var list = new List<string>();
            var cur = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q)
                {
                    if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; } else q = false; }
                    else cur.Append(c);
                }
                else if (c == '"') q = true;
                else if (c == ',') { list.Add(cur.ToString()); cur.Length = 0; }
                else cur.Append(c);
            }
            list.Add(cur.ToString());
            return list;
        }

        // --- Which task is on --------------------------------------------------------------------------------------

        static PlayMakerFSM Manager()
        {
            if (em != null) return em;
            var go = GameObject.Find("Root/GeneralCanvas/EventManager");
            if (go == null) return null;
            foreach (var f in go.GetComponents<PlayMakerFSM>()) if (f.FsmName == "EventManagement") return em = f;
            return null;
        }

        /// <summary>Call once per frame (Update).</summary>
        public static void Update()
        {
            if (S == null || Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.25f;
            try { Check(); }
            catch (Exception e) { TouchPlugin.Log.LogError("Touch events: " + e); nextCheck = Time.unscaledTime + 10f; }
        }

        static void Check()
        {
            var f = Manager();
            if (f == null) { if (active != null) End("no session"); Permission.SetNoTouching(false, "no session"); return; }
            var v = f.FsmVariables;
            if (Permission.GropeSesh && S.TouchEvents.Value)
            {
                var forced = v.GetFsmBool("ForcedReward");
                // EventManagement's CheckBools tests ForcedReward before the ending (OrgTime, Her Choice's decision...):
                // once she wants to end, stop forcing and take ours back, or the session never ends.
                bool ending = Flag(v, "OrgTime") || Flag(v, "EndlessModeTime") || Flag(v, "Post Game") || Flag(v, "PostSessionEvent") || Flag(v, "EdgeChallengeTime");
                if (ending)
                {
                    if (forcing && forced != null && forced.Value) forced.Value = false;
                    if (forcing) TouchPlugin.Log.LogInfo("Touch: Grope sesh: the session is ending, rewards no longer forced.");
                    forcing = false;
                }
                // Otherwise the game clears it when a task is confirmed; on again at once, so the next one is a reward too.
                else if (forced != null && !forced.Value) { forced.Value = true; forcing = true; }
            }
            else forcing = false;
            var textVar = v.GetFsmString("EventText");
            string text = textVar != null ? textVar.Value ?? "" : "";
            var sceneVar = v.GetFsmGameObject("SceneAnimation");
            string scene = sceneVar != null && sceneVar.Value != null ? sceneVar.Value.name : null;
            HandsOff(text, scene);
            Ev now = null;
            foreach (var e in Events)
            {
                if (text.IndexOf(e.Phrase, StringComparison.OrdinalIgnoreCase) < 0) continue;
                // The pose has to be one of the event's own (the text stays up after the task ends).
                if (scene != null && !e.Scenes.Split(',').Any(x => x.Trim().Replace("Special_", "") == scene)) continue;
                now = e;
                break;
            }
            if (!S.TouchEvents.Value) now = null;
            if (now == active) return;
            if (active != null) End("task over");
            if (now != null) Begin(now, scene);
        }

        static bool forcing;

        // --- Hands off during the default punishment ---------------------------------------------------------------

        const string HandsOffPhrase = "hands off", PunishScene = "Animate_Angry";
        static Component shownText;
        static Transform eventCanvas;
        static float nextTextScan;

        /// <summary>The visible task text with the hands-off phrase in it, or null. The text sits in one of several
        /// places on the EventManager canvas (the timed-task panel for this one), so look through all of them,
        /// keep the one found and rescan at most once a second.</summary>
        static string ShownText()
        {
            if (shownText != null && shownText.gameObject.activeInHierarchy)
            {
                var t = AutoContinue.TextOf(shownText);
                if (t != null && t.IndexOf(HandsOffPhrase, StringComparison.OrdinalIgnoreCase) >= 0) return t;
            }
            shownText = null;
            if (Time.unscaledTime < nextTextScan) return null;
            nextTextScan = Time.unscaledTime + 1f;
            if (eventCanvas == null) { var g = GameObject.Find("Root/GeneralCanvas/EventManager"); if (g == null) return null; eventCanvas = g.transform; }
            foreach (var c in eventCanvas.GetComponentsInChildren<Component>(false))
            {
                if (c == null || c.GetType().Name.IndexOf("Text", StringComparison.Ordinal) < 0) continue;
                var t = AutoContinue.TextOf(c);
                if (t == null || t.IndexOf(HandsOffPhrase, StringComparison.OrdinalIgnoreCase) < 0) continue;
                shownText = c;
                if (c.name != lastTextAt) { lastTextAt = c.name; TouchPlugin.Log.LogInfo("Touch: hands-off text found on " + c.transform.parent.name + "/" + c.name + "."); }
                return t;
            }
            return null;
        }
        static string lastTextAt;
        static bool wasPunishPose;
        static float handsOffGone = -1f;

        /// <summary>The punishment in her angry pose, with "keep your hands off" in its text: no touching while it's on screen.
        /// (EventText may still hold the row's template with all three wordings, so the text on screen decides; it
        /// has to be gone for 2 s to end the rule, in case something else shows there for a moment.)</summary>
        static void HandsOff(string eventText, string scene)
        {
            bool pose = scene == PunishScene;
            if (pose != wasPunishPose)
            {
                wasPunishPose = pose;
                if (pose) TouchPlugin.Log.LogInfo("Touch: her angry pose (" + scene + "), task text \"" + Short(eventText) + "\".");
            }
            string shown = pose ? ShownText() : null;
            bool on = S.HandsOff.Value && pose && (shown != null
                || (eventText.IndexOf('#') < 0 && eventText.IndexOf(HandsOffPhrase, StringComparison.OrdinalIgnoreCase) >= 0));
            if (on)
            {
                handsOffGone = -1f;
                if (!Permission.NoTouching) Permission.SetNoTouching(true, "her punishment says \"" + Short(shown ?? eventText) + "\"; task text \"" + Short(eventText) + "\"");
                return;
            }
            if (!Permission.NoTouching) return;
            if (!pose || !S.HandsOff.Value) { handsOffGone = -1f; Permission.SetNoTouching(false, !S.HandsOff.Value ? "setting off" : "her pose is now " + (scene ?? "none")); return; }
            if (handsOffGone < 0f) handsOffGone = Time.unscaledTime;
            else if (Time.unscaledTime - handsOffGone >= 2f) { handsOffGone = -1f; Permission.SetNoTouching(false, "the hands-off text is gone"); }
        }

        static string Short(string s)
        {
            s = (s ?? "").Replace("\n", " ").Trim();
            return s.Length > 90 ? s.Substring(0, 90) + "..." : s;
        }
        static bool Flag(FsmVariables v, string name) { var b = v.GetFsmBool(name); return b != null && b.Value; }

        static void Begin(Ev e, string scene)
        {
            active = e;
            activeSince = Time.unscaledTime;
            // In a Grope sesh she's offering everything; otherwise a scene allows Hands-on.
            Permission.Grant(Permission.GropeSesh ? Permission.Intimate : Permission.HandsOn);
            Asmr.Start(e.Sounds);
            TouchPlugin.Log.LogInfo("Touch event: " + e.Name + " (" + (scene ?? "scene not set") + "): " + Permission.Name(Permission.GropeSesh ? Permission.Intimate : Permission.HandsOn) + " allowed" + (e.Placed ? "" : ", she comes close") + (Asmr.Ready ? ", ASMR on." : "; no ASMR sounds found."));
        }

        static void End(string why)
        {
            if (active == null) return;
            TouchPlugin.Log.LogInfo("Touch event over: " + active.Name + " (" + why + ", " + (Time.unscaledTime - activeSince).ToString("F0") + " s).");
            active = null;
            Permission.Grant(Permission.None);
            Asmr.Stop();
        }

        // --- She reacts to your hands ------------------------------------------------------------------------------

        /// <summary>From Feelings: hands on her now (holding or resting).</summary>
        public static void Touching(bool any, bool holding) { if (active != null && any) Asmr.Soon(holding ? 1.5f : 3f); }

        public static void Grabbed() { if (active != null) Asmr.React(new[] { "ASMRGasp", "Uhhh", "MuffledMoan", "SMOTHERAUDIO/ASMRGasp" }); }

        public static void Slapped() { if (active != null) Asmr.React(new[] { "ASMRGasp", "ASMRGiggle", "Uhhh" }); }

        /// <summary>A sound from her (one of these ASMR groups) at a point, e.g. her head; during an event, at your ears.
        /// False if there's no such clip here (outside a session) or the volume is off.</summary>
        public static bool Voice(string[] kinds, Vector3 at) { return S != null && (Asmr.Running ? S.AsmrVolume.Value : S.TouchSounds.Value) > 0f && Asmr.PlayAt(kinds, at); }

        // --- She comes close ---------------------------------------------------------------------------------------

        static Transform girl;
        static Vector3 offset, lastBase, lastWritten;
        static bool applied;

        /// <summary>Call in the late step, before the hands and zones: moves her toward you during an event.</summary>
        public static void LateStep(float dt)
        {
            try { Approach(dt); }
            catch (Exception e) { TouchPlugin.Log.LogError("Touch events (come close): " + e); offset = Vector3.zero; applied = false; girl = null; }
            Asmr.Tick();
        }

        static void Approach(float dt)
        {
            if (active != null && girl == null)
            {
                var f = Manager();
                var gv = f != null ? f.FsmVariables.GetFsmGameObject("GirlCharacter") : null;
                girl = gv != null && gv.Value != null ? gv.Value.transform : null;
            }
            if (girl == null) { offset = Vector3.zero; applied = false; return; }

            var t = girl;
            var cur = t.position;
            var basePos = applied && (cur - lastWritten).sqrMagnitude < 1e-10f ? lastBase : cur;

            var want = Vector3.zero;
            var cam = Camera.main;
            if (active != null && !active.Placed && cam != null && S.ComeClose.Value)
            {
                var anim = t.GetComponent<Animator>();
                Transform refBone = null;
                if (anim != null && anim.isHuman)
                    refBone = active.Hips ? anim.GetBoneTransform(HumanBodyBones.Hips)
                        : anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
                if (refBone != null)
                {
                    var from = refBone.position - (cur - basePos); // where it is without our offset
                    var h = Vector3.ProjectOnPlane(cam.transform.position - from, Vector3.up);
                    float d = h.magnitude, close = Mathf.Max(0.15f, S.CloseDistance.Value);
                    if (d > close) want = Vector3.ClampMagnitude(h / d * (d - close), 1.2f);
                }
            }
            offset = Vector3.Lerp(offset, want, 1f - Mathf.Exp(-dt / 0.7f));
            if (active == null && offset.sqrMagnitude < 1e-6f)
            {
                if (applied) t.position = basePos;
                offset = Vector3.zero; applied = false; girl = null;
                return;
            }
            t.position = basePos + offset;
            lastBase = basePos; lastWritten = t.position; applied = true;
        }

        // --- ASMR: the game's own recordings -----------------------------------------------------------------------

        static class Asmr
        {
            class Clip { public AudioClip C; public float Vol; public AudioSource From; }
            static Dictionary<string, List<Clip>> groups;
            static GameObject holder;
            static AudioSource[] ears;
            static AudioSource breath, mouth;
            static float lastFind = -100f;
            static Vector3 mouthAt;
            static string[] pool;
            static float next, busyUntil, lastReact, breathFade;
            static bool running;

            public static bool Ready { get { return groups != null && groups.Count > 0; } }
            public static bool Running { get { return running; } }

            /// <summary>The clips under the session's ASMR players (inactive objects too), by group ("ASMRMmmm", "SMOTHERAUDIO/ASMRGasp").</summary>
            static void Find()
            {
                lastFind = Time.unscaledTime;
                groups = new Dictionary<string, List<Clip>>();
                foreach (var a in Resources.FindObjectsOfTypeAll<AudioSource>())
                {
                    if (a == null || a.clip == null || !a.gameObject.scene.IsValid()) continue;
                    Transform clipsRoot = null, group = null;
                    for (var p = a.transform; p != null && p.parent != null; p = p.parent)
                        if (p.parent.name == "SoundClips") { group = p; clipsRoot = p.parent; break; }
                    if (clipsRoot == null || clipsRoot.parent == null) continue;
                    string player = clipsRoot.parent.name;
                    if (player != "ASMRPLAYER" && player != "SMOTHERAUDIO") continue;
                    string key = player == "ASMRPLAYER" ? group.name : player + "/" + group.name;
                    List<Clip> list;
                    if (!groups.TryGetValue(key, out list)) groups[key] = list = new List<Clip>();
                    if (list.Any(c => c.C == a.clip)) continue;
                    list.Add(new Clip { C = a.clip, Vol = a.volume > 0.05f ? a.volume : 0.55f, From = a });
                }
                if (groups.Count > 0)
                    TouchPlugin.Log.LogInfo("Touch events: ASMR clips " + string.Join(", ", groups.Select(kv => kv.Key + " " + kv.Value.Count).ToArray()) + ".");
            }

            static void Ensure()
            {
                if (holder != null) return;
                holder = new GameObject("TouchASMR");
                UnityEngine.Object.DontDestroyOnLoad(holder);
                ears = new AudioSource[2];
                for (int i = 0; i < 2; i++)
                {
                    var g = new GameObject(i == 0 ? "Left" : "Right");
                    g.transform.SetParent(holder.transform, false);
                    ears[i] = g.AddComponent<AudioSource>();
                    ears[i].playOnAwake = false;
                }
                breath = holder.AddComponent<AudioSource>();
                breath.playOnAwake = false;
                breath.loop = true;
                var mg = new GameObject("Mouth");
                mg.transform.SetParent(holder.transform, false);
                mouth = mg.AddComponent<AudioSource>();
                mouth.playOnAwake = false;
            }

            public static bool PlayAt(string[] kinds, Vector3 at)
            {
                if (groups == null || (groups.Count == 0 && Time.unscaledTime - lastFind > 10f)) Find();
                if (groups.Count == 0) return false;
                Ensure();
                var c = Pick(kinds);
                if (c == null) return false;
                if (running) { Play(c, true); return true; } // an event: at your ears, like the rest
                Setup(mouth, c);
                mouth.spatialBlend = 1f;
                mouth.rolloffMode = AudioRolloffMode.Logarithmic;
                mouth.minDistance = 0.6f;
                mouth.maxDistance = 10f;
                mouth.dopplerLevel = 0f;
                mouthAt = at;
                mouth.transform.position = at;
                mouth.clip = c.C;
                mouth.volume = Mathf.Clamp01(c.Vol * S.TouchSounds.Value);
                mouth.Play();
                return true;
            }

            public static void Start(string[] sounds)
            {
                if (groups == null || groups.Count == 0) Find();
                Ensure();
                pool = sounds;
                running = true;
                next = Time.unscaledTime + 1.2f;
                busyUntil = 0f;
                breathFade = 0f;
                var b = Pick(new[] { "BreathingLoop" });
                if (b != null)
                {
                    Setup(breath, b);
                    breath.clip = b.C;
                    breath.volume = 0f;
                    breath.Play();
                }
            }

            public static void Stop() { running = false; }

            /// <summary>The session's players are gone: find the clips again next time.</summary>
            public static void Forget() { groups = null; running = false; }

            public static void Soon(float within)
            {
                if (!running) return;
                float at = Mathf.Max(busyUntil + 0.3f, Time.unscaledTime + within);
                if (next > at) next = at;
            }

            public static void React(string[] kinds)
            {
                if (!running || Time.unscaledTime - lastReact < 1.2f) return;
                lastReact = Time.unscaledTime;
                var c = Pick(kinds);
                if (c != null) Play(c, true);
            }

            static Clip Pick(string[] kinds)
            {
                if (groups == null || kinds == null) return null;
                var have = kinds.Where(k => groups.ContainsKey(k) && groups[k].Count > 0).ToList();
                if (have.Count == 0) return null;
                var list = groups[have[UnityEngine.Random.Range(0, have.Count)]];
                return list[UnityEngine.Random.Range(0, list.Count)];
            }

            static void Setup(AudioSource s, Clip c)
            {
                var f = c.From;
                if (f != null)
                {
                    s.outputAudioMixerGroup = f.outputAudioMixerGroup;
                    s.spatialBlend = f.spatialBlend;
                    s.rolloffMode = f.rolloffMode;
                    s.minDistance = f.minDistance;
                    s.maxDistance = f.maxDistance;
                    s.pitch = f.pitch;
                }
            }

            static void Play(Clip c, bool now)
            {
                int side = UnityEngine.Random.Range(0, 2);
                var s = ears[side];
                if (s == null) return;
                if (now) foreach (var e in ears) if (e != null && e.isPlaying) e.Stop();
                Setup(s, c);
                s.clip = c.C;
                s.volume = Mathf.Clamp01(c.Vol * S.AsmrVolume.Value);
                s.Play();
                busyUntil = Time.unscaledTime + c.C.length;
            }

            /// <summary>Every frame: keep the sources at your ears, play the next sound when it's time, fade the breathing.</summary>
            public static void Tick()
            {
                if (holder == null) return;
                var cam = Camera.main;
                if (cam != null)
                {
                    var ct = cam.transform;
                    holder.transform.SetPositionAndRotation(ct.position + ct.forward * 0.03f, ct.rotation);
                    // Close to each ear, a little in front, like the game's ASMR player.
                    ears[0].transform.localPosition = new Vector3(-0.09f, -0.02f, 0.04f);
                    ears[1].transform.localPosition = new Vector3(0.09f, -0.02f, 0.04f);
                }
                if (mouth != null && mouth.isPlaying) mouth.transform.position = mouthAt;
                float dt = Time.unscaledDeltaTime;
                breathFade = Mathf.MoveTowards(breathFade, running ? 1f : 0f, dt / (running ? 2f : 1f));
                if (breath != null && breath.clip != null)
                {
                    breath.volume = Mathf.Clamp01(0.35f * breathFade * S.AsmrVolume.Value);
                    if (!running && breathFade <= 0f && breath.isPlaying) breath.Stop();
                }
                if (!running || S.AsmrVolume.Value <= 0f) return;
                float now = Time.unscaledTime;
                if (now < next || now < busyUntil) return;
                var c = Pick(pool);
                if (c != null) Play(c, false);
                next = busyUntil + UnityEngine.Random.Range(1.5f, 4.5f);
            }
        }
    }
}
