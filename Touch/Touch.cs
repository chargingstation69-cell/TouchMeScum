// Touch â€” touch the succubus with your VR hands. Phase 1: slaps.
//
// Each frame, after all of the game's own LateUpdates (a step added to Unity's player loop, so the pose is
// final: animation, IK, spring bones):
//   1. her hit zones are placed on her bones (Body.Refresh);
//   2. the VR hands are read from the controllers (Hand.UpdateXR);
//   3. a hand entering a zone fast enough is a slap: the chest gets a push through ChestPhysics, the controller
//      vibrates, and she reacts (face, flinch, sound);
//   4. running reactions are applied on top of the pose.
//
// Settings: Options -> Mods (ModsMenu.cs) and BepInEx\config\touch.cfg.
// Desktop testing (no headset): Insert swings a test hand at the next zone, Backslash a gentle one, Delete runs the
// next test grab (or finger), End shows the hit zones. No modifiers: in a session the game's Keybind Manager opens
// its menu when Ctrl, Shift or Alt is let go, and F1-F3 press its task buttons.

using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.Mono;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.XR;
using VRM;

namespace Touch
{
    class Settings
    {
        public ConfigEntry<bool> Enabled, ShowHands, Reactions, ShowZones, Grab, Prints, Feelings, MoodEffects, SlapAway, NeedPermission, TouchEvents, ComeClose, NeckHold, HairPush, AutoContinue, LookAtHand, TakesHand, HandsOff, PunishTest, OpeningTint, CloseUps, MouthBite, ContractToggles, ContractTicked;
        public ConfigEntry<float> HandSize, HandTilt, HandOpacity, MinSpeed, FullSpeed, ChestGain, ChestStiffness, ChestDrag, Haptics, Expression, Flinch, Volume, GrabStretch, ReleaseBounce,
            DentDepth, Ripple, PrintStrength, PrintFade, Enjoyment, Patience, Lean, PunishAfter, EventWeight, CloseDistance, AsmrVolume, TouchSounds, Paybacks, LipsSpread, MouthStretch;
        public ConfigEntry<KeyCode> TestKey, GentleKey, GrabKey, ZonesKey;
        public ConfigEntry<string> OnlyEvent;

        public static Settings Bind(ConfigFile c)
        {
            const string H = "Hands", S = "Slaps", G = "Grab", R = "Reactions", L = "Looks", F = "Feelings", P = "Permission", E = "Events", D = "Debug";
            return new Settings
            {
                Enabled = c.Bind(H, "Enabled", true, "Let your VR hands touch her."),
                ShowHands = c.Bind(H, "Show hands", true, "Show see-through hands where your controllers are."),
                HandSize = c.Bind(H, "Hand size", 0.04f, "Radius of the palm's contact area, in meters (also scales the ghost hand)."),
                HandTilt = c.Bind(H, "Hand tilt", 0f, "Tilts the hand up (negative) or down (positive) against the controller, in degrees, so the ghost hand lines up with your real one."),
                HandOpacity = c.Bind(H, "Hand opacity", 0.35f, "How solid the ghost hands look (0-1)."),
                MinSpeed = c.Bind(S, "Slap speed", 0.8f, "How fast (m/s) a hand must hit to count as a slap. Slower contact is just a touch (a light buzz)."),
                FullSpeed = c.Bind(S, "Full-strength speed", 3.5f, "Hand speed (m/s) for a full-strength slap."),
                ChestGain = c.Bind(S, "Chest slap strength", 1.0f, "How hard a slap sets the chest bouncing (1 = normal)."),
                ChestStiffness = c.Bind(S, "Chest stiffness", 0.75f, "How fast her breasts spring back after a grab or slap, when her chest has no spring bones of its own (the game's own girl). Lower = softer, higher = firmer."),
                ChestDrag = c.Bind(S, "Chest drag", 0.05f, "How fast that bounce dies out (0-1). Low = keeps bouncing, 0.3+ = settles quickly."),
                Haptics = c.Bind(S, "Vibration", 1.0f, "Controller vibration strength on hits (0 = off)."),
                Grab = c.Bind(G, "Enabled", true, "Press grip with your palm on her butt or chest to hold it; grip harder (or pull the trigger) to squeeze, move to pull, let go and it bounces back."),
                GrabStretch = c.Bind(G, "Grab stretch", 0.04f, "How far (meters) a held spot can be pulled before it stops following your hand."),
                ReleaseBounce = c.Bind(G, "Release bounce", 1.0f, "How much of your hand's speed carries into the bounce when you let go (0 = none)."),
                Reactions = c.Bind(R, "Enabled", true, "She reacts to slaps: face, flinch, sound."),
                Expression = c.Bind(R, "Expression strength", 1.0f, "How strongly her face reacts (0-1)."),
                Flinch = c.Bind(R, "Flinch", 1.0f, "How much her body flinches (0 = none, 2 = a lot)."),
                Volume = c.Bind(R, "Slap sound volume", 0.8f, "Volume of the slap sound (0 = off)."),
                DentDepth = c.Bind(L, "Finger dents", 1.0f, "How deep your fingers press into her while holding (0 = off, 1 = normal). Needs a Model Shaders look (not Off)."),
                Ripple = c.Bind(L, "Slap ripple", 1.0f, "How much her skin ripples where a slap lands (0 = off)."),
                Prints = c.Bind(L, "Handprints", true, "Slaps leave a red handprint on her skin that fades."),
                PrintStrength = c.Bind(L, "Handprint strength", 1.0f, "How red a full-strength slap's handprint is (0-1.5)."),
                PrintFade = c.Bind(L, "Handprint fade time", 30f, "Seconds until a handprint has faded away."),
                Feelings = c.Bind(F, "Enabled", true, "She enjoys or minds being touched: gentle holds and a resting palm please her, rough squeezes, long holds and slaps annoy her. Shows on her face and in how she leans."),
                MoodEffects = c.Bind(F, "Mood effects", true, "In a session, touching changes her mood: enjoyment raises it, annoyance can make her Angry (rolled with her Wrathful/Moody personality)."),
                SlapAway = c.Bind(F, "Slap your hand away", true, "Annoyed past her limit while you hold her, she swats your hand away and won't be grabbed for a few seconds."),
                Enjoyment = c.Bind(F, "Enjoyment", 1.0f, "How quickly she comes to enjoy your touch (0 = never, 1 = normal, 3 = very quickly)."),
                Patience = c.Bind(F, "Patience", 1.0f, "How much she puts up with before getting annoyed (0.25 = very little, 1 = normal, 4 = a lot)."),
                Lean = c.Bind(F, "Lean", 1.0f, "How much she leans into a touch she likes, or away from one she doesn't (0 = not at all)."),
                TouchSounds = c.Bind(F, "Touch sounds", 1.0f, "Volume of her voice when you touch her outside touch events: mmm while she enjoys a gentle hold or a resting palm more and more, a gasp at a squeeze, a giggle at a playful slap, an annoyed uhh, and the moans and giggles of the other body parts (0 = off). Touch events use ASMR volume."),
                LookAtHand = c.Bind(F, "She looks at your hand", true, "When a hand starts touching her she glances at it: her eyes, and her head part of the way."),
                Paybacks = c.Bind(F, "Rewards for good touching", 5f, "In a session, 30 s of touching she enjoys (and no offences) earns +1 session Favor, raises her mood and sometimes makes her next task a reward. At most this many times a session, once a minute (0 = off)."),
                NeedPermission = c.Bind(P, "Needs permission", true, "In a session she only lets you touch her if you asked with Favor, in Request Favors -> Roleplay: 'Touch Me' (100) for caresses and slaps, 'Hands-on' (300) for grabbing too. Touching her without it is an offence. Off = always allowed (and the two requests are hidden)."),
                NeckHold = c.Bind(P, "Neck holding", false, "Let your hand take hold of her neck (grip). Off = her neck can only be caressed and tickled."),
                HandsOff = c.Bind(P, "Hands off during punishment", true, "When her punishment orders you to keep your hands off (the game's default punishment), touching her at all is an offence until it's over, whatever you asked for with Favor. Works with 'Needs permission' off too."),
                PunishAfter = c.Bind(P, "Offences before punishment", 3f, "How many offences (touching her without permission) before her next task is a punishment. 0 = never punish."),
                TouchEvents = c.Bind(E, "Touch events", true, "Add reward tasks where she lets you touch her: she cups her breasts, smothers you with them, bends over, bounces, shows her butt or squats over you, comes close and makes ASMR sounds (the game's own) while Hands-on is allowed. In a Grope sesh, also body-part worship tasks (feet, armpits, butt, breasts, belly, thighs, crotch) for each worship kink ticked in the contract, with touching allowed. Takes effect from the next session."),
                ContractToggles = c.Bind(E, "Contract checkboxes", true, "Each touch scene is a kink in Contract -> Kinks (Touch Breasts, Touch Smother, Touch Bend Over, Touch Bouncy, Touch Butt, Touch Squat, and Touch Worship for the Grope sesh worship tasks), and only the ticked ones come up; the session's toggle revisions can change them too. They're all ticked for you once. Off = no checkboxes, every touch scene can come up. Takes effect from the next game start."),
                ContractTicked = c.Bind(E, "Contract scenes ticked", false, "Set by Touch once every touch scene has been ticked in the contract for you (and saved). Set it back to false to have them all ticked again at the next start."),
                EventWeight = c.Bind(E, "Touch event weight", 3f, "How often the touch events come up among her rewards (the game's own rewards are 1-5). Takes effect from the next session."),
                ComeClose = c.Bind(E, "She comes close", true, "During a touch event she moves toward you until her chest (or hips) is within reach."),
                CloseDistance = c.Bind(E, "Close distance", 0.45f, "How close she comes during a touch event: distance in meters from your head to her chest (or hips), level with the floor."),
                AsmrVolume = c.Bind(E, "ASMR volume", 1.0f, "Volume of her ASMR sounds during touch events (0 = off)."),
                TakesHand = c.Bind(E, "She takes your hand", true, "During a touch event she now and then holds a hand out to you. Put a hand on hers and press grip: she leads it onto her breast (her butt in the butt scene), holds it there a moment, then lets go. Let go of grip, or pull more than 40 cm away, and she lets go."),
                LipsSpread = c.Bind(L, "Lips spread", 1.0f, "How far her lips part around a finger in her (and dent at a fingertip pressing there), instead of the finger going through her (0 = off, 1 = normal, 1.5 = most). Works with any Model Shaders look, Off included."),
                OpeningTint = c.Bind(L, "Opening tint", true, "A dark opening shows between her parted lips while a finger is in her."),
                MouthStretch = c.Bind(L, "Mouth stretch", 1.0f, "How far her mouth stretches when you hook it with a finger (grip with a finger in her mouth, then pull): 1 = a corner up to 2.5 cm, 0 = off, 1.5 = most."),
                MouthBite = c.Bind(F, "She bites", true, "Annoyed (or pulled too hard for too long) with your finger in her mouth, she bites it and pushes it out."),
                HairPush = c.Bind(L, "Hands move her hair", true, "Your hands push her hair (and other hair-like physics) aside when they pass through it."),
                ShowZones = c.Bind(D, "Show hit zones", false, "Draw the areas that react to touch."),
                TestKey = c.Bind(D, "Test slap", KeyCode.Insert, "Desktop testing: swing a test hand at the next hit zone."),
                GentleKey = c.Bind(D, "Gentle test slap key", KeyCode.Backslash, "Desktop testing: a gentle swing at the next hit zone."),
                GrabKey = c.Bind(D, "Test grab key", KeyCode.Delete, "Desktop testing: grab, pull and let go of the next part (or put a finger in her). No Ctrl/Shift/Alt combinations: the game opens its menu on those."),
                CloseUps = c.Bind(D, "Close-up pictures (testing)", false, "Desktop testing: the test finger (Test grab key) takes close-up pictures of her opening at each stage, from a camera of its own, to the TouchShots folder in BepInEx. Also on with Auto-continue."),
                ZonesKey = c.Bind(D, "Show hit zones key", KeyCode.End, "Toggle drawing the hit zones."),
                AutoContinue = c.Bind(D, "Auto-continue (testing)", false, "Desktop testing: in a session, press the game's own Ready / Yes / Done / OK / Confirm / Continue / Sorry / Thank You buttons by itself, so a test session reaches the touch scenes without clicking. Never presses Cum, Edge, Pay, Mercy, Accept, Spin or Bye; in a touch scene it waits 45 s, and meanwhile runs the test grabs."),
                OnlyEvent = c.Bind(D, "Only touch event (testing)", "", "Desktop testing: the name of one touch event (TouchBreasts, TouchSmother, TouchBendOver, TouchBouncy, TouchButt, TouchSquat; in a Grope sesh also WorshipTouchFeet, WorshipTouchArmpit, WorshipTouchButt, WorshipTouchBreasts, WorshipTouchBelly, WorshipTouchThighs, WorshipTouchCrotch); the others get weight 0, so a Grope sesh runs only that one. Several names with commas, and a trailing * (WorshipTouch*) work too. Empty = all. Takes effect from the next session; never leave it set."),
                PunishTest = c.Bind(D, "Punishment test (testing)", false, "Desktop testing, with auto-continue: the session starts with a punishment, and the only one possible is the game's default punishment, always worded 'keep your hands off'. Auto-continue runs the test grabs through it (offences). Takes effect from the next session; never leave it on."),
            };
        }
    }

    [BepInPlugin("touch", "Touch", "0.1.0")]
    [BepInDependency("VSVRMod2")] // VR only: the VR side (camera rig, controllers) comes from VSVRMod2
    public class TouchPlugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        static TouchPlugin instance;
        Settings S;
        internal static Settings Current;

        readonly List<Body> bodies = new List<Body>();
        Hand[] hands;
        Hand testHand;
        readonly Hand[] allHands = new Hand[3];
        Transform rig;
        float nextScan, nextRigSearch;
        int testZone;
        int errors;
        ZoneView view;

        bool vrOnly; // set in Start once VR is confirmed; nothing runs before that

#if DESKTOP_TEST
        const bool DesktopTest = true; // build.ps1 -DesktopTest: runs without VR, for testing on a monitor only
#else
        const bool DesktopTest = false;
#endif
        static bool NoVrLaunch() { return !DesktopTest && Environment.GetCommandLineArgs().Any(a => a.Equals("-novr", StringComparison.OrdinalIgnoreCase)); }

        void Awake()
        {
            Log = Logger;
            if (NoVrLaunch())
            {
                Log.LogInfo("Touch is VR only: off in this NO VR launch.");
                enabled = false;
                return;
            }
            S = Settings.Bind(Config);
            Current = S;
        }

        /// <summary>After every plugin's Awake: VSVRMod2 has decided by now whether the game runs in VR.</summary>
        void Start()
        {
            if (S == null) return;
            var vr = HarmonyLib.AccessTools.TypeByName("VSVRMod2.VSVRMod");
            var noVR = vr != null ? HarmonyLib.AccessTools.Field(vr, "noVR") : null;
            bool off = false;
            try { off = noVR != null && noVR.IsStatic && (bool)noVR.GetValue(null); } catch { }
            if (vr == null || (off && !DesktopTest))
            {
                Log.LogInfo("Touch is VR only: " + (vr == null ? "VSVRMod2 isn't loaded" : "VSVRMod2 is running without VR") + ", so Touch stays off.");
                enabled = false;
                return;
            }
            Init();
        }

        void Init()
        {
            vrOnly = true;
            instance = this;
            hands = new[] { new Hand("L", true, XRNode.LeftHand, false), new Hand("R", false, XRNode.RightHand, false) };
            testHand = new Hand("Test", false, XRNode.RightHand, true);
            view = new ZoneView();

            ModsMenu.AddSection("Touch", b =>
            {
                b.Header("Touch (VR hands)");
                b.Toggle("Touch", S.Enabled);
                b.Toggle("Show hands", S.ShowHands);
                b.Slider("Hand size", S.HandSize, 0.015f, 0.08f, v => (v * 100f).ToString("F1") + " cm");
                b.Slider("Hand tilt", S.HandTilt, -60f, 60f, v => v.ToString("F0") + " deg");
                b.Slider("Hand opacity", S.HandOpacity, 0.05f, 1f, v => (v * 100f).ToString("F0") + "%");
                b.Slider("Slap speed", S.MinSpeed, 0.3f, 3f, v => v.ToString("F1") + " m/s");
                b.Slider("Full-strength speed", S.FullSpeed, 1f, 8f, v => v.ToString("F1") + " m/s");
                b.Slider("Chest slap strength", S.ChestGain, 0f, 3f, v => v.ToString("F1"));
                b.Slider("Chest stiffness", S.ChestStiffness, 0.1f, 4f, v => v.ToString("F2"));
                b.Slider("Chest drag", S.ChestDrag, 0f, 1f, v => v.ToString("F2"));
                b.Slider("Vibration", S.Haptics, 0f, 1f, v => (v * 100f).ToString("F0") + "%");
                b.Toggle("Grab", S.Grab);
                b.Slider("Grab stretch", S.GrabStretch, 0.01f, 0.1f, v => (v * 100f).ToString("F1") + " cm");
                b.Slider("Release bounce", S.ReleaseBounce, 0f, 3f, v => v.ToString("F1"));
                b.Header("Touch Reactions");
                b.Toggle("Reactions", S.Reactions);
                b.Slider("Expression", S.Expression, 0f, 1f, v => (v * 100f).ToString("F0") + "%");
                b.Slider("Flinch", S.Flinch, 0f, 2f, v => v.ToString("F1"));
                b.Slider("Slap sound", S.Volume, 0f, 1f, v => (v * 100f).ToString("F0") + "%");
                b.Toggle("Show hit zones", S.ShowZones);
                b.Header("Touch Feelings");
                b.Toggle("Feelings", S.Feelings);
                b.Toggle("Mood effects", S.MoodEffects);
                b.Toggle("Slap your hand away", S.SlapAway);
                b.Slider("Enjoyment", S.Enjoyment, 0f, 3f, v => v.ToString("F1"));
                b.Slider("Patience", S.Patience, 0.25f, 4f, v => v.ToString("F2"));
                b.Slider("Lean", S.Lean, 0f, 2f, v => v.ToString("F1"));
                b.Slider("Touch sounds", S.TouchSounds, 0f, 1.5f, v => (v * 100f).ToString("F0") + "%");
                b.Toggle("She looks at your hand", S.LookAtHand);
                b.Slider("Rewards for good touching", S.Paybacks, 0f, 10f, v => v < 0.5f ? "off" : v.ToString("F0") + " a session");
                b.Toggle("Needs permission", S.NeedPermission);
                b.Toggle("Hands off during punishment", S.HandsOff);
                b.Toggle("Neck holding", S.NeckHold);
                b.Slider("Offences before punishment", S.PunishAfter, 0f, 10f, v => v < 0.5f ? "never" : v.ToString("F0"));
                b.Header("Touch Events");
                b.Toggle("Touch events", S.TouchEvents);
                b.Slider("Touch event weight", S.EventWeight, 1f, 10f, v => v.ToString("F0"));
                b.Toggle("She comes close", S.ComeClose);
                b.Slider("Close distance", S.CloseDistance, 0.2f, 1f, v => (v * 100f).ToString("F0") + " cm");
                b.Slider("ASMR volume", S.AsmrVolume, 0f, 1.5f, v => (v * 100f).ToString("F0") + "%");
                b.Toggle("She takes your hand", S.TakesHand);
                b.Header("Touch Looks");
                b.Slider("Finger dents", S.DentDepth, 0f, 2f, v => v.ToString("F1"));
                b.Slider("Slap ripple", S.Ripple, 0f, 2f, v => v.ToString("F1"));
                b.Toggle("Handprints", S.Prints);
                b.Slider("Lips spread", S.LipsSpread, 0f, 1.5f, v => v < 0.05f ? "off" : v.ToString("F1"));
                b.Toggle("Opening tint", S.OpeningTint);
                b.Slider("Mouth stretch", S.MouthStretch, 0f, 1.5f, v => v < 0.05f ? "off" : v.ToString("F1"));
                b.Toggle("She bites", S.MouthBite);
                b.Toggle("Hands move her hair", S.HairPush);
                b.Slider("Handprint strength", S.PrintStrength, 0f, 1.5f, v => (v * 100f).ToString("F0") + "%");
                b.Slider("Handprint fade time", S.PrintFade, 5f, 120f, v => v.ToString("F0") + " s");
            });

            InstallLateStep();
            Permission.Install(S);
            VsvrInput.Hands = hands;
            var harmony = new HarmonyLib.Harmony("touch");
            try { VsvrInput.Install(harmony); }
            catch (Exception e) { Log.LogError("Couldn't patch VSVRMod2's controller checks: " + e); }
            try { TouchEvents.Install(S, harmony); }
            catch (Exception e) { Log.LogError("Touch events couldn't hook the task lists: " + e); }
            try { Contract.Install(S, harmony); }
            catch (Exception e) { Log.LogError("Touch couldn't hook the contract's toggle tables: " + e); }
            if (S.AutoContinue.Value)
            {
                try { AutoContinue.Install(harmony); }
                catch (Exception e) { Log.LogWarning("Auto-continue couldn't hook Debug.Log: " + e.Message); }
            }
            Log.LogInfo("Touch ready. XR device active: " + XRSettings.isDeviceActive + (XRSettings.isDeviceActive ? " (" + XRSettings.loadedDeviceName + ")" : "") + ".");
        }

        // --- Player loop ---------------------------------------------------------------------------------------

        struct TouchLateStep { }

        /// <summary>Run our step right after all LateUpdates, before skinning and rendering.</summary>
        static void InstallLateStep()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                if (loop.subSystemList[i].type != typeof(UnityEngine.PlayerLoop.PreLateUpdate)) continue;
                var subs = loop.subSystemList[i].subSystemList.ToList();
                if (subs.Any(x => x.type == typeof(TouchLateStep))) return;
                int at = subs.FindIndex(x => x.type == typeof(UnityEngine.PlayerLoop.PreLateUpdate.ScriptRunBehaviourLateUpdate));
                subs.Insert(at >= 0 ? at + 1 : subs.Count, new PlayerLoopSystem { type = typeof(TouchLateStep), updateDelegate = Step });
                loop.subSystemList[i].subSystemList = subs.ToArray();
                PlayerLoop.SetPlayerLoop(loop);
                Log.LogInfo("Touch step added after LateUpdate" + (at >= 0 ? "." : " (LateUpdate step not found; added at the end of PreLateUpdate)."));
                return;
            }
            Log.LogError("Touch: PreLateUpdate not found in the player loop; touch is inactive.");
        }

        static void Step()
        {
            var p = instance;
            if (p == null) return;
            try { p.LateStep(); }
            catch (Exception e)
            {
                if (p.errors++ < 5) Log.LogError("Touch step failed: " + e);
            }
        }

        // --- Per frame --------------------------------------------------------------------------------------------

        void Update()
        {
            if (!vrOnly) return;
            if (Input.GetKeyDown(S.ZonesKey.Value))
            {
                S.ShowZones.Value = !S.ShowZones.Value;
                Log.LogInfo("Touch hit zones " + (S.ShowZones.Value ? "shown" : "hidden"));
            }
            if (Input.GetKeyDown(S.TestKey.Value)) StartTestSwing(false);
            if (Input.GetKeyDown(S.GentleKey.Value)) StartTestSwing(true);
            if (Input.GetKeyDown(S.GrabKey.Value)) StartTestGrab();

            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 2f;
                ModsMenu.TryBuild(Log);
                Scan();
            }
            Body.DumpCrotch = S.CloseUps.Value;
            Permission.Update();
            TouchEvents.Update();
            Contract.Update();
            AutoContinue.Update(S);
            // Auto-continue also runs the test grabs through a touch scene, one after another (desktop testing).
            var offering = bodies.FirstOrDefault(x => x.Go != null && x.Offering);
            if (S.AutoContinue.Value && offering != null && !XRSettings.isDeviceActive && !testHand.TestRunning && testHand.GuidedBy == null) StartTestTakeHand(offering);
            if (S.AutoContinue.Value && (TouchEvents.Active || (S.PunishTest.Value && Permission.NoTouching)) && !XRSettings.isDeviceActive && !testHand.TestRunning && Time.unscaledTime >= nextAutoGrab
                && !bodies.Any(x => x.Go != null && x.Guiding))
            {
                nextAutoGrab = Time.unscaledTime + 1.5f;
                StartTestGrab();
            }
            // Close-up pictures on: the finger tests (pussy, anus, then her mouth) run once by themselves, 25 s after she
            // shows up, so the lips can be checked without pressing keys in the game.
            if (S.CloseUps.Value && closeUpRuns < 3 && !XRSettings.isDeviceActive && !testHand.TestRunning)
            {
                var cb = bodies.FirstOrDefault(x => x.Go != null && x.Go.activeInHierarchy && x.HipsBone != null && x.Holes() != null);
                if (cb == null) closeUpAt = -1f;
                else if (closeUpAt < 0f) { closeUpAt = Time.unscaledTime + 25f; testHand.EnsureBuilt(); } // load the hand now: a load hitch would throw the picture timing off
                else if (Time.unscaledTime >= closeUpAt)
                {
                    var hole = closeUpRuns == 2 ? cb.MouthHole() : cb.Holes().FirstOrDefault(x => x.Anal == (closeUpRuns == 1));
                    closeUpRuns++;
                    closeUpAt = Time.unscaledTime + 8f;
                    if (hole != null)
                    {
                        Log.LogInfo("Close-up test " + closeUpRuns + " of 3 (Close-up pictures on).");
                        if (hole.Mouth) StartTestMouth(cb, hole); else StartTestFinger(cb, hole);
                    }
                }
            }
            // ...and takes a picture of each touch scene once, 8 s in.
            // (keyed on the scene's name: one scene can follow another with no gap)
            if (TouchEvents.ActiveName != wasEvent) { wasEvent = TouchEvents.ActiveName; hairReportAt = wasEvent != null ? Time.unscaledTime + 8f : -1f; }
            if (S.AutoContinue.Value && hairReportAt > 0f && Time.unscaledTime >= hairReportAt)
            {
                hairReportAt = -1f;
                Shots.Schedule(this, "scene", 0f);
            }
        }

        string wasEvent;
        float hairReportAt = -1f;
        int closeUpRuns;
        float closeUpAt = -1f;

        float nextAutoGrab;

        void Scan()
        {
            for (int i = bodies.Count - 1; i >= 0; i--)
                if (bodies[i].Go == null) { bodies[i].Destroy(); bodies.RemoveAt(i); }
            foreach (var meta in FindObjectsOfType<VRMMeta>())
            {
                var g = meta.gameObject;
                if (g.transform.Find("Face") == null || g.transform.Find("Body") == null) continue;
                var a = g.GetComponent<Animator>();
                if (a == null || !a.isHuman || bodies.Any(b => b.Go == g)) continue;
                var body = new Body(g);
                if (!body.Usable) continue;
                bodies.Add(body);
                Log.LogInfo("Touch: found " + PathOf(g.transform));
            }
        }

        void LateStep()
        {
            float dt = Time.unscaledDeltaTime;
            bool on = S.Enabled.Value;
            TouchEvents.LateStep(dt);

            var live = new List<Body>();
            foreach (var b in bodies)
                if (b.Go != null && b.Refresh(dt)) live.Add(b);

            // VR hands.
            if (on && XRSettings.isDeviceActive)
            {
                if (rig == null && Time.unscaledTime >= nextRigSearch)
                {
                    nextRigSearch = Time.unscaledTime + 1f;
                    var g = GameObject.Find("VRCameraOffset");
                    rig = g != null ? g.transform : null;
                }
                foreach (var h in hands) h.UpdateXR(rig, S);
            }
            else foreach (var h in hands) { h.SetInactive(); h.Grip = h.Trigger = 0f; }

            testHand.UpdateTest(S, dt);

            allHands[0] = hands[0]; allHands[1] = hands[1]; allHands[2] = testHand;
            // She offers, takes and leads a hand (before the grabs: grip on a hand she holds goes to her).
            foreach (var b in live) b.GuideStep(allHands, S, dt);

            foreach (var h in hands) GrabLogic.Update(h, live, S);
            GrabLogic.Update(testHand, live, S);

            // What each hand's fingers stop on.
            foreach (var h in allHands) SetSurface(h, live);
            Body.MoveHandColliders(allHands, S);

            if (on)
            {
                for (int hi = 0; hi < hands.Length; hi++) Detect(hi, hands[hi], live);
                Detect(2, testHand, live);
            }

            foreach (var b in live) b.Feel(dt, allHands, S);
            foreach (var b in live) b.ApplyReactions(Time.deltaTime > 0f ? dt : 0f, S);
            // Her pose is final now: put the drawn hands on her and pose the fingers (and the finger pads the dents use).
            foreach (var h in allHands) { GrabLogic.PlaceHand(h); Body.PlaceGuided(h); h.Pose(dt); }
            // Her lips part around a finger in her (blend shapes on her body mesh, and the dark opening).
            foreach (var b in live) b.LipsStep(allHands, S, dt);
            // Her mouth opens around a finger and stretches where it's hooked (blend shapes on her face mesh).
            foreach (var b in live) { try { b.MouthStep(allHands, S, dt); } catch (Exception e) { if (mouthFails++ < 3) Log.LogWarning("Mouth step failed: " + e); } }
            Marks.Push(allHands, S);
            view.Draw(S.ShowZones.Value ? live : null);
        }

        /// <summary>What a hand's fingers stop on: the held zone (kept where it was relative to the hand when grabbed),
        /// else the nearest zone just under the palm, else nothing.</summary>
        static void SetSurface(Hand h, List<Body> live)
        {
            h.Surface = null; h.SurfaceShift = Vector3.zero;
            h.Holding = h.Held != null;
            if (!h.Active || h.GuidedBy != null) return; // a hand she holds touches nothing else
            var g = h.Held;
            if (g != null)
            {
                if (g.Ref != null && g.Z.Valid)
                {
                    h.Surface = g.Z;
                    h.SurfaceShift = h.Center - g.Ref.TransformPoint(g.GraspLocal);
                }
                return;
            }
            float best = 0.06f;
            foreach (var b in live)
                foreach (var z in b.Zones)
                {
                    if (!z.Valid) continue;
                    float d = Vector3.Distance(h.Center, z.Closest(h.Center)) - z.R;
                    if (d > -0.005f && d < best) { best = d; h.Surface = z; }
                }
        }

        /// <summary>Check one hand against every zone: entering a zone fast enough is a slap.</summary>
        void Detect(int handId, Hand h, List<Body> live)
        {
            foreach (var b in live)
            {
                bool[] inside;
                if (!b.Inside.TryGetValue(handId, out inside)) b.Inside[handId] = inside = new bool[b.Zones.Count];
                if (!h.Active || h.GuidedBy != null) { for (int i = 0; i < inside.Length; i++) inside[i] = false; continue; }
                bool holding = h.Held != null;

                bool hit = false;
                for (int zi = 0; zi < b.Zones.Count; zi++)
                {
                    var z = b.Zones[zi];
                    if (!z.Valid) { inside[zi] = false; continue; }
                    var p = z.Closest(h.Center);
                    float d = Vector3.Distance(h.Center, p);
                    float reach = z.R + h.Radius;
                    if (inside[zi])
                    {
                        if (d > reach * 1.15f + 0.005f) inside[zi] = false; // left the zone (with some slack)
                        continue;
                    }
                    if (d > reach) continue;
                    inside[zi] = true;
                    if (hit || holding) continue; // one hit per hand per frame (the most specific zone); none while holding

                    var n = d > 1e-4f ? (h.Center - p) / d : z.Out; // out of the zone, toward the hand
                    var rel = h.Velocity - z.Vel;
                    float approach = -Vector3.Dot(rel, n);
                    float now = Time.unscaledTime;
                    if (approach >= S.MinSpeed.Value && now - z.LastHit > 0.12f && now - h.LastSlap > 0.3f)
                    {
                        hit = true;
                        z.LastHit = now;
                        h.LastSlap = now;
                        float t = Mathf.Clamp01((approach - S.MinSpeed.Value) / Mathf.Max(0.1f, S.FullSpeed.Value - S.MinSpeed.Value));
                        Slap(b, z, h, rel, t, approach, p + n * z.R);
                        Marks.Slap(b, z, h, -n, t, S);
                        b.OnSlap(z, t, S);
                    }
                    else if (approach > 0.15f && now - h.LastSlap > 0.3f)
                    {
                        hit = true;
                        h.Buzz(0.12f * S.Haptics.Value, 0.02f);
                    }
                }
            }
        }

        void Slap(Body b, Zone z, Hand h, Vector3 rel, float t, float speed, Vector3 at)
        {
            var dir = rel.normalized;
            string pushed = "";
            if (z.Kind == ZoneKind.Chest)
            {
                var c = b.ChestPhys;
                if (c != null) pushed = ", chest joints pushed: " + c.Impulse(z.Left, dir * (0.4f + 1.6f * t) * S.ChestGain.Value);
            }
            h.Buzz((0.3f + 0.7f * t) * S.Haptics.Value, 0.025f + 0.05f * t);
            b.React(z, t, dir, at, S);
            Log.LogInfo(string.Format("Slap: {0} hand -> {1}, {2:F1} m/s (strength {3:F2}){4}.", h.IsTest ? "test" : (h.Left ? "left" : "right"), z.Name, speed, t, pushed));
        }

        // --- Desktop test swing ---------------------------------------------------------------------------------

        static readonly string[] TestOrder = { "ButtL", "ButtR", "ChestL", "ChestR", "CheekL", "CheekR", "Head", "Belly", "ThighL", "ThighR", "HandL", "HandR", "Neck", "HipL", "HipR", "Crotch", "Anus", "FootL", "FootR" };

        void StartTestSwing(bool gentle)
        {
            var b = bodies.FirstOrDefault(x => x.Go != null && x.Go.activeInHierarchy && x.Zones.Any(q => q.Valid));
            if (b == null) { Log.LogInfo("Test slap: no character to touch."); return; }
            Zone z = null;
            for (int k = 0; k < TestOrder.Length && z == null; k++)
            {
                var name = TestOrder[(testZone + k) % TestOrder.Length];
                z = b.Zones.FirstOrDefault(x => x.Name == name && x.Valid);
                if (z != null) testZone = (testZone + k + 1) % TestOrder.Length;
            }
            if (z == null) return;
            // Start well outside the zone and stop a little inside, along the zone's outward direction.
            float speed = gentle ? 1.2f : 3.2f;
            var target = z.Center + z.Out * (z.R * 0.6f);
            var from = target + z.Out * (0.3f + testHand.Radius);
            var to = target - z.Out * (z.R * 0.4f);
            var fingers = Vector3.ProjectOnPlane(Vector3.up, z.Out);
            if (fingers.sqrMagnitude < 1e-4f) fingers = Vector3.ProjectOnPlane(Vector3.forward, z.Out);
            fingers.Normalize();
            // The test hand is a right hand: its palm faces -X, so X must point out of the zone.
            var rot = Quaternion.LookRotation(fingers, Vector3.Cross(fingers, z.Out));
            testHand.Layer = HandLayer(b);
            testHand.StartTest(from, to, rot, Vector3.Distance(from, to) / speed);
            Log.LogInfo("Test slap at " + z.Name + (gentle ? " (gentle)" : "") + " on " + b.Go.name + ".");
        }

        static readonly string[] GrabOrder = { "ButtL", "ButtR", "ChestL", "ChestR", "ThighL", "HipL", "Head", "Crotch", "Vagina", "Anus", "Mouth", "FootL", "Neck" };
        int mouthFails;
        int testGrab;

        /// <summary>Desktop test: the test hand rests on the next butt cheek or breast, grips, pulls, holds, lets go.</summary>
        void StartTestGrab()
        {
            var b = bodies.FirstOrDefault(x => x.Go != null && x.Go.activeInHierarchy && x.Zones.Any(q => q.Valid));
            if (b == null) { Log.LogInfo("Test grab: no character to touch."); return; }
            Zone z = null;
            for (int k = 0; k < GrabOrder.Length && z == null; k++)
            {
                var name = GrabOrder[(testGrab + k) % GrabOrder.Length];
                if (name == "Mouth")
                {
                    var mh = b.MouthHole();
                    if (mh == null) continue;
                    testGrab = (testGrab + k + 1) % GrabOrder.Length;
                    StartTestMouth(b, mh);
                    return;
                }
                if (name == "Vagina" || name == "Anus")
                {
                    var hs = b.Holes();
                    var hole = hs != null ? hs.FirstOrDefault(x => x.Anal == (name == "Anus")) : null;
                    if (hole == null) continue;
                    testGrab = (testGrab + k + 1) % GrabOrder.Length;
                    StartTestFinger(b, hole);
                    return;
                }
                z = b.Zones.FirstOrDefault(x => x.Name == name && x.Valid);
                if (z != null) testGrab = (testGrab + k + 1) % GrabOrder.Length;
            }
            if (z == null) return;
            var side = Vector3.ProjectOnPlane(z.Out, b.Up).normalized;
            // Palm resting on the surface, approached slowly enough not to be a slap.
            var touch = z.Center + z.Out * (z.R + testHand.Radius * 0.5f);
            var start = touch + z.Out * 0.25f;
            var pullDir = z.Kind == ZoneKind.Butt ? (b.Up * 0.8f + z.Out * 0.5f).normalized : (b.Up * 0.7f + z.Out * 0.5f + side * 0.2f).normalized;
            var pulled = touch + pullDir * 0.06f;
            var keys = new List<Hand.Key>
            {
                new Hand.Key(0f, start, 0f),
                new Hand.Key(0.5f, touch, 0f),
                new Hand.Key(0.7f, touch, 1f),     // grip
                new Hand.Key(1.4f, pulled, 1f),    // pull
                new Hand.Key(1.9f, pulled, 1f),    // hold
                new Hand.Key(1.95f, pulled, 0f),   // let go
                new Hand.Key(2.5f, pulled + z.Out * 0.2f, 0f),
            };
            var fingers = Vector3.ProjectOnPlane(Vector3.up, z.Out);
            if (fingers.sqrMagnitude < 1e-4f) fingers = Vector3.ProjectOnPlane(Vector3.forward, z.Out);
            fingers.Normalize();
            testHand.Layer = HandLayer(b);
            // Auto-continue alternates: every other round of grabs the hand stays still in the world while she moves
            // (as a VR hand held still does), to see whether a grab holds through her animation (Bouncy).
            bool still = S.AutoContinue.Value && stillRound;
            if (testGrab == 0) stillRound = !stillRound;
            testHand.StartTest(keys, Quaternion.LookRotation(fingers, Vector3.Cross(fingers, z.Out)), still ? null : b.HipsBone);
            Log.LogInfo("Test grab at " + z.Name + " on " + b.Go.name + (still ? " (hand held still in the world)." : "."));
            if (S.AutoContinue.Value) Shots.Schedule(this, z.Name + (still ? "_still" : ""), 1.3f);
            if (S.AutoContinue.Value && z.Kind == ZoneKind.Chest && chestChecks < 12) { chestChecks++; StartCoroutine(ChestCheck(b, z.Left)); }
        }

        int chestChecks;

        /// <summary>Desktop test: the test hand goes to her offered hand, grips, follows where she leads, lets go.</summary>
        void StartTestTakeHand(Body b)
        {
            testHand.EnsureBuilt();
            var cam = Camera.main;
            var at = b.OfferPos;
            var toward = cam != null ? Vector3.ProjectOnPlane(cam.transform.position - at, b.Up) : Vector3.forward;
            toward = toward.sqrMagnitude > 1e-4f ? toward.normalized : Vector3.forward;
            Vector3 spot;
            if (!b.GuideSpot(out spot)) spot = at;
            const float meet = 0.6f, grip = 0.75f, lead = 0.35f + 1.6f, press = 1.2f;
            var keys = new List<Hand.Key>
            {
                new Hand.Key(0f, at + toward * 0.25f, 0f),
                new Hand.Key(meet, at, 0f),
                new Hand.Key(grip, at, 1f),                       // take her hand
                new Hand.Key(grip + 0.35f, at, 1f),
                new Hand.Key(grip + lead, spot + toward * 0.03f, 1f), // follow her lead
                new Hand.Key(grip + lead + press, spot + toward * 0.03f, 1f),
                new Hand.Key(grip + lead + press + 0.1f, spot + toward * 0.03f, 0f),
                new Hand.Key(grip + lead + press + 1.0f, spot + toward * 0.25f, 0f),
            };
            // Palm down onto her offered palm, fingers toward her.
            var fingers = -toward;
            testHand.Layer = HandLayer(b);
            testHand.StartTest(keys, Quaternion.LookRotation(fingers, Vector3.Cross(fingers, b.Up)), b.HipsBone);
            Log.LogInfo("Test: taking her offered hand on " + b.Go.name + ".");
            Shots.Schedule(this, "HandOffer", 0.3f);
            Shots.Schedule(this, "HandGuide", grip + 0.35f + 1.0f);
            Shots.Schedule(this, "HandPress", grip + lead + 0.6f);
        }

        /// <summary>
        /// Desktop test: how far her drawn breasts actually move during a test chest grab. Her skin is baked just before
        /// the grip and again while it's pulled, in her chest bone's space (so her own movement mostly cancels), and the
        /// held breast is compared with the other one.
        /// </summary>
        System.Collections.IEnumerator ChestCheck(Body b, bool left)
        {
            yield return new WaitForSecondsRealtime(0.55f);
            var chest = b.ChestBone ?? b.HipsBone;
            if (b.Go == null || chest == null || b.ChestPhys == null) yield break;
            Vector3 cHeld, cOther;
            float r = 0.09f * b.Scale;
            if (!b.ChestPhys.Center(left, out cHeld) || !b.ChestPhys.Center(!left, out cOther)) yield break;
            var p0 = new List<Vector3>(); var n0 = new List<Vector3>();
            Skin.All(b.Go, x => true, p0, n0);
            var l0 = p0.Select(p => chest.InverseTransformPoint(p)).ToList();
            var held = new List<int>(); var other = new List<int>();
            // Her hair hangs over her chest in some poses (bent over) and swings: leave its vertices out.
            var isHair = new bool[p0.Count];
            {
                int at = 0;
                foreach (var mr in Skin.Renderers(b.Go))
                {
                    int count = mr.sharedMesh != null ? mr.sharedMesh.vertexCount : 0;
                    if (mr.name.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0)
                        for (int k = at; k < at + count && k < isHair.Length; k++) isHair[k] = true;
                    at += count;
                }
            }
            for (int i = 0; i < p0.Count; i++)
            {
                if (isHair[i]) continue;
                if ((p0[i] - cHeld).sqrMagnitude < r * r) held.Add(i);
                else if ((p0[i] - cOther).sqrMagnitude < r * r) other.Add(i);
            }
            yield return new WaitForSecondsRealtime(1.1f);
            if (b.Go == null || chest == null) yield break;
            var p1 = new List<Vector3>(); var n1 = new List<Vector3>();
            Skin.All(b.Go, x => true, p1, n1);
            if (p1.Count != p0.Count) { Log.LogInfo("Chest check: her meshes changed during the grab; skipped."); yield break; }
            Func<List<int>, string> moved = idx =>
            {
                if (idx.Count == 0) return "no vertices";
                float max = 0f, sum = 0f;
                foreach (var i in idx) { float d = (chest.InverseTransformPoint(p1[i]) - l0[i]).magnitude * chest.lossyScale.x; max = Mathf.Max(max, d); sum += d; }
                return string.Format("up to {0:F1} cm (mean {1:F1} cm, {2} vertices)", max * 100f, sum / idx.Count * 100f, idx.Count);
            };
            Log.LogInfo(string.Format("Chest check on {0} ({1}): held breast moved {2}; other breast {3}.", b.Go.name, left ? "ChestL" : "ChestR", moved(held), moved(other)));
            // Per mesh: which of her meshes the held breast's vertices are on (the same order Skin.All baked them in).
            var parts = new List<string>();
            int start = 0;
            foreach (var mr in Skin.Renderers(b.Go))
            {
                int count = mr.sharedMesh != null ? mr.sharedMesh.vertexCount : 0;
                var mine = held.Where(i => i >= start && i < start + count).ToList();
                if (mine.Count >= 50) parts.Add(mr.name + " " + moved(mine));
                start += count;
            }
            if (parts.Count > 0 && start == p0.Count) Log.LogInfo("Chest check, held breast by mesh: " + string.Join("; ", parts.ToArray()) + ".");

            // After letting go (the test hand lets go ~0.3 s after the measure above): has her chest settled back to
            // how it was before the grab? A breast left out of shape shows here.
            yield return new WaitForSecondsRealtime(2.5f);
            if (b.Go == null || chest == null) yield break;
            p1.Clear(); n1.Clear();
            Skin.All(b.Go, x => true, p1, n1);
            if (p1.Count != p0.Count) yield break;
            Log.LogInfo(string.Format("Chest check on {0} ({1}), 2 s after letting go: held breast {2} from before the grab; other breast {3}.", b.Go.name, left ? "ChestL" : "ChestR", moved(held), moved(other)));
        }

        bool stillRound;

        /// <summary>Desktop test: a finger to her opening, in slowly, out, in again, one quick push, a "come here" curl, then out.</summary>
        void StartTestFinger(Body b, Hole hole)
        {
            testHand.EnsureBuilt();
            int digit = hole.Anal ? 0 : 1;
            var entry = b.HoleEntry(hole); var axis = b.HoleAxis(hole);
            // As the drawn hand will be: pointing along the axis, palm toward her front.
            var rot = testHand.PalmOnto(Vector3.ProjectOnPlane(b.Fwd, axis).normalized, axis);
            rot = Quaternion.FromToRotation(rot * testHand.DirLocalOf(digit), axis) * rot;
            float size = Mathf.Max(0.005f, S.HandSize.Value) / 0.04f;
            var tipLocal = testHand.TipLocalOf(digit) * size;
            Func<float, Vector3> at = depth => entry + axis * depth - rot * tipLocal; // palm center for a fingertip this deep
            var keys = new List<Hand.Key>
            {
                new Hand.Key(0f, at(-0.20f), 0f, 0f),
                new Hand.Key(0.6f, at(-0.02f), 0f, 0f),
                new Hand.Key(0.8f, at(-0.003f), 0f, 0f),  // fingertip pressing at the opening (a dent)
                new Hand.Key(0.85f, at(-0.003f), 0f, 1f), // trigger: finger in
                new Hand.Key(1.6f, at(0.04f), 0f, 1f),    // in, slowly
                new Hand.Key(2.2f, at(0.01f), 0f, 1f),    // out a little
                new Hand.Key(2.9f, at(0.05f), 0f, 1f),    // in again
                new Hand.Key(3.4f, at(0.015f), 0f, 1f),
                new Hand.Key(3.52f, at(0.055f), 0f, 1f),  // a quick push: she flinches
                new Hand.Key(3.75f, at(0.045f), 0f, 1f),
                new Hand.Key(4.0f, at(0.045f), 1f, 1f),   // grip: the finger(s) curl in her
                new Hand.Key(4.25f, at(0.045f), 0f, 1f),
                new Hand.Key(4.4f, at(0.045f), 0f, 1f),
                new Hand.Key(4.45f, at(0.045f), 0f, 0f),  // trigger let go: out
                new Hand.Key(5.0f, at(-0.20f), 0f, 0f),
            };
            testHand.Layer = HandLayer(b);
            testHand.StartTest(keys, rot, b.HipsBone);
            Log.LogInfo(string.Format("Test finger in her {0} on {1}{2}.", hole.Name, b.Go.name, !hole.Anal && b.ClothedBelow ? " (she's clothed: expect a cupped rub instead)" : ""));
            if (S.AutoContinue.Value) Shots.Schedule(this, "Finger_" + hole.Name, 2.7f);
            if (S.AutoContinue.Value || S.CloseUps.Value)
            {
                // Close-ups of her lips at each stage (times as in the keys above).
                Shots.CloseUp(this, b, hole, "0_before", 0.3f);
                Shots.CloseUp(this, b, hole, "1_tip", 0.82f);
                Shots.CloseUp(this, b, hole, "2_in4cm", 1.65f);
                Shots.CloseUp(this, b, hole, "3_out1cm", 2.25f);
                Shots.CloseUp(this, b, hole, "4_in5cm", 2.95f);
                Shots.CloseUp(this, b, hole, "5_push", 3.56f);
                Shots.CloseUp(this, b, hole, "2_in4cm", 1.7f, true);  // with the hand: how it's posed
                Shots.CloseUp(this, b, hole, "5_curl", 4.02f, true);
                Shots.CloseUp(this, b, hole, "6_out", 4.7f);
                Shots.CloseUp(this, b, hole, "7_after", 5.6f);
            }
        }

        /// <summary>Desktop test: a finger in her mouth, slid to her left corner, hooked and pulled out (then down),
        /// unhooked, moved to the middle, hooked behind her lower lip and pulled down, then out.</summary>
        void StartTestMouth(Body b, Hole hole)
        {
            testHand.EnsureBuilt();
            var E = b.HoleEntry(hole); var A = b.HoleAxis(hole);
            Vector3 L = b.HeadLeft, U = b.HeadUp, F = -A;
            var rot = testHand.PalmOnto(Vector3.ProjectOnPlane(-U, A).normalized, A);
            rot = Quaternion.FromToRotation(rot * testHand.DirLocalOf(0), A) * rot;
            float size = Mathf.Max(0.005f, S.HandSize.Value) / 0.04f, k = b.Scale;
            var tipLocal = testHand.TipLocalOf(0) * size;
            float cl = b.MouthCorner(true);
            Func<float, float, Vector3, Vector3> at = (depth, lat, extra) => E + A * (depth * k) + L * lat + extra * k - rot * tipLocal;
            var none = Vector3.zero;
            var outPull = L * 0.025f + F * 0.004f;
            var keys = new List<Hand.Key>
            {
                new Hand.Key(0f, at(-0.12f, 0f, none), 0f, 0f),
                new Hand.Key(0.6f, at(-0.02f, 0f, none), 0f, 0f),
                new Hand.Key(0.8f, at(-0.002f, 0f, none), 0f, 0f),     // fingertip at her lips: she parts them
                new Hand.Key(0.85f, at(-0.002f, 0f, none), 0f, 1f),    // trigger: in
                new Hand.Key(1.5f, at(0.03f, 0f, none), 0f, 1f),
                new Hand.Key(2.0f, at(0.03f, cl, none), 0f, 1f),       // along her lips to her left corner
                new Hand.Key(2.1f, at(0.03f, cl, none), 0f, 1f),
                new Hand.Key(2.35f, at(0.03f, cl, none), 1f, 1f),      // grip: hooked
                new Hand.Key(3.0f, at(0.03f, cl, outPull), 1f, 1f),    // pulled out to the side
                new Hand.Key(3.2f, at(0.03f, cl, outPull), 1f, 1f),
                new Hand.Key(3.6f, at(0.03f, cl, outPull - U * 0.015f), 1f, 1f), // and down
                new Hand.Key(3.9f, at(0.03f, cl, none), 1f, 1f),
                new Hand.Key(4.1f, at(0.03f, cl, none), 0f, 1f),       // unhooked
                new Hand.Key(4.5f, at(0.03f, 0f, none), 0f, 1f),       // to the middle
                new Hand.Key(4.7f, at(0.03f, 0f, none), 1f, 1f),       // hooked behind her lower lip
                new Hand.Key(5.2f, at(0.03f, 0f, -U * 0.015f + F * 0.005f), 1f, 1f), // pulled down
                new Hand.Key(5.5f, at(0.03f, 0f, -U * 0.015f + F * 0.005f), 1f, 1f),
                new Hand.Key(5.8f, at(0.03f, 0f, none), 0f, 1f),
                new Hand.Key(6.0f, at(0.03f, 0f, none), 0f, 0f),       // trigger let go: out
                new Hand.Key(6.5f, at(-0.12f, 0f, none), 0f, 0f),
            };
            testHand.Layer = HandLayer(b);
            testHand.StartTest(keys, rot, b.HeadBone);
            Log.LogInfo(string.Format("Test finger in her mouth on {0} (corner {1:F1} cm from the middle).", b.Go.name, cl * 100f));
            if (S.AutoContinue.Value) Shots.Schedule(this, "Finger_mouth", 3.2f);
            if (S.AutoContinue.Value || S.CloseUps.Value)
            {
                Shots.CloseUp(this, b, hole, "0_before", 0.3f);
                Shots.CloseUp(this, b, hole, "1_lips", 0.83f);
                Shots.CloseUp(this, b, hole, "2_in3cm", 1.6f);
                Shots.CloseUp(this, b, hole, "3_corner", 2.2f);
                Shots.CloseUp(this, b, hole, "4_hookOut", 3.15f);
                Shots.CloseUp(this, b, hole, "4_hookOut", 3.17f, true);
                Shots.CloseUp(this, b, hole, "5_outDown", 3.75f);
                Shots.CloseUp(this, b, hole, "6_lowerLip", 5.4f);
                Shots.CloseUp(this, b, hole, "6_lowerLip", 5.42f, true);
                Shots.CloseUp(this, b, hole, "7_after", 6.8f);
            }
        }

        /// <summary>
        /// The layer to draw the ghost hand on: the layer of her visible meshes (preferring one the main camera
        /// draws). Her root object's own layer isn't always drawn: in a session GirlCharacter sits on layer 11,
        /// which PrimaryCamera leaves out, while her meshes are on a layer it does draw.
        /// </summary>
        internal static int HandLayer(Body b)
        {
            var cam = Camera.main;
            int mask = cam != null ? cam.cullingMask : ~0;
            int first = -1;
            foreach (var r in b.Go.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (r == null || !r.enabled) continue;
                int l = r.gameObject.layer;
                if ((mask & (1 << l)) != 0) return l;
                if (first < 0) first = l;
            }
            if ((mask & (1 << b.Go.layer)) != 0 || first < 0) return b.Go.layer;
            return first;
        }

        internal static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        void OnDestroy()
        {
            if (!vrOnly) return;
            foreach (var h in hands) h.Destroy();
            testHand.Destroy();
            view.Clear();
            Marks.Clear();
            if (instance == this) instance = null;
        }
    }

    /// <summary>Draws the hit zones as see-through spheres (debugging).</summary>
    class ZoneView
    {
        readonly List<Transform> pool = new List<Transform>();
        readonly Dictionary<ZoneKind, Material> mats = new Dictionary<ZoneKind, Material>();
        GameObject root;

        static Color ColorOf(ZoneKind k)
        {
            switch (k)
            {
                case ZoneKind.Butt: return new Color(1f, 0.3f, 0.5f, 0.25f);
                case ZoneKind.Chest: return new Color(1f, 0.6f, 0.2f, 0.25f);
                case ZoneKind.Cheek: return new Color(1f, 1f, 0.2f, 0.3f);
                case ZoneKind.Head: return new Color(0.4f, 0.6f, 1f, 0.2f);
                case ZoneKind.Belly: return new Color(0.3f, 1f, 0.5f, 0.2f);
                case ZoneKind.Thigh: return new Color(0.7f, 0.4f, 1f, 0.2f);
                case ZoneKind.Crotch: return new Color(1f, 0.2f, 0.2f, 0.3f);
                case ZoneKind.Anus: return new Color(0.8f, 0.1f, 0.5f, 0.35f);
                case ZoneKind.Mouth: return new Color(1f, 0.35f, 0.45f, 0.35f);
                case ZoneKind.Neck: return new Color(1f, 0.8f, 0.6f, 0.3f);
                case ZoneKind.Hip: return new Color(0.9f, 0.5f, 0.9f, 0.25f);
                case ZoneKind.Foot: return new Color(0.6f, 0.9f, 0.3f, 0.3f);
                default: return new Color(0.3f, 1f, 1f, 0.3f);
            }
        }

        public void Draw(List<Body> bodies)
        {
            int used = 0;
            if (bodies != null)
            {
                if (root == null) { root = new GameObject("Touch zones"); UnityEngine.Object.DontDestroyOnLoad(root); }
                float now = Time.unscaledTime;
                foreach (var b in bodies)
                    foreach (var z in b.Zones)
                    {
                        if (!z.Valid) continue;
                        // Capsules: a row of spheres.
                        int n = (z.B - z.A).sqrMagnitude < 1e-6f ? 1 : Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(z.A, z.B) / z.R) + 1, 2, 8);
                        bool flash = now - z.LastHit < 0.25f;
                        for (int i = 0; i < n; i++)
                        {
                            var s = Get(used++, z.Kind, flash);
                            if (s.gameObject.layer != b.Go.layer) s.gameObject.layer = b.Go.layer;
                            s.position = n == 1 ? z.A : Vector3.Lerp(z.A, z.B, i / (float)(n - 1));
                            s.localScale = Vector3.one * (z.R * 2f);
                        }
                    }
            }
            for (int i = used; i < pool.Count; i++) if (pool[i].gameObject.activeSelf) pool[i].gameObject.SetActive(false);
        }

        Transform Get(int i, ZoneKind kind, bool flash)
        {
            while (pool.Count <= i)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                var col = g.GetComponent<Collider>();
                if (col != null) UnityEngine.Object.Destroy(col);
                g.name = "Zone";
                g.transform.SetParent(root.transform, false);
                var r = g.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                pool.Add(g.transform);
            }
            var t = pool[i];
            if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
            t.GetComponent<Renderer>().sharedMaterial = Mat(kind, flash);
            return t;
        }

        Material Mat(ZoneKind kind, bool flash)
        {
            // Flashing zones use a separate, brighter material per kind (keys offset past the enum range).
            var key = flash ? (ZoneKind)(100 + (int)kind) : kind;
            Material m;
            if (!mats.TryGetValue(key, out m))
            {
                var shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default") ?? Shader.Find("Standard");
                var c = ColorOf(kind);
                if (flash) c = new Color(1f, 1f, 1f, 0.6f);
                m = new Material(shader) { name = "Touch zone", color = c, renderQueue = 3050 };
                mats[key] = m;
            }
            return m;
        }

        public void Clear()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
            foreach (var m in mats.Values) if (m != null) UnityEngine.Object.Destroy(m);
            pool.Clear(); mats.Clear();
        }
    }
}
