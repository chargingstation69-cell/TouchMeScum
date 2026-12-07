// Grab — hold her butt or chest with the grip button, squeeze with the grip (or trigger), pull, let go.
// The trigger alone, with the fingertip at one of her openings, puts a finger in her (Snap.cs TryFinger).
// When the palm is in several zones at once, the one whose middle it's nearest for its size wins (Nearest).
//
//   * Grip pressed while the palm touches a butt cheek or a breast = grab. The spot under the palm is
//     remembered relative to her hips (butt) or chest bone (chest), so it moves with her.
//   * While held, the hand's distance from that spot pulls the flesh (soft limit "Grab stretch"):
//     chest through ChestPhysics.Hold (the butt and other parts are held in place). Squeezing presses in a little.
//   * Letting go (or the hand slipping too far away) hands it back to the spring physics with the hand's
//     speed, so it rebounds.
//   * Soft rumble while holding, stronger with squeeze and stretch.
//
// VSVRMod2 also reads the controllers: the trigger clicks the highlighted UI button (choices, safeword menu),
// both grips held 1-2 s recenter the camera, and a quick grip tap toggles its greenscreen UI. So while a hand
// is near enough to grab, or holding, or still has the buttons down afterwards, that hand's grip and trigger
// are hidden from VSVRMod2 (a Harmony postfix on its Controller.CountGripsPressed / IsATriggerPressed).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.XR;

namespace Touch
{
    class Grab
    {
        public Body B;
        public Zone Z;
        public Transform Ref;       // the bone the grasp point moves with
        public Vector3 GraspLocal;  // the palm's position at grab time, in Ref's space
        public float Start;
        public float PeakStretch;
        public int Joints; // chest joints turned while holding (for the log)
        public Vector3 Pull;  // how far the held spot is pulled (and pressed in) this frame, world
        public float Squeeze; // 0-1
        public float Stretch; // 0-1: how far toward the stretch limit the held spot is pulled now

        // Where the drawn hand sits on her (GrabLogic.Attach): her skin around the palm, in SkinRef's space.
        public Transform SkinRef;
        public Skin.Patch Patch;
        public Vector3 AttachLocal, NormalLocal, FwdLocal; // the palm's spot, out of her, the finger direction
        public Vector3 ShiftAtGrab;                        // the skin's extra shift when the patch was baked (Body.SkinShift)
        public HandStyle Style;

        // A finger in her (GrabLogic.TryFinger).
        public bool Finger, Inside;
        public int Digit;    // which fingers: 0 the index (anus, mouth), 1 middle and ring (pussy)
        public Hole Hole;
        public float Depth, DepthSpeed, PeakDepth, Used;
        public float Hook, HookSpeed; // the finger's curl from the grip, 0-1, and how fast it changes (1/s)
        // In her mouth (Mouth.cs): where along her lips the finger is (m, + toward her left), hooked or not, the hooked
        // spot (head space), the pull on it (soft, and as the hand pulls), and since when it's pulled past 90%.
        public float HookX, OverSince = -1f, PeakStretchM;
        public bool Hooked;
        public Vector3 HookRefLocal, MouthPull, MouthRaw;
        public bool SnapLogged;
    }

    static partial class GrabLogic
    {
        public const float PressAt = 0.55f, LetGoAt = 0.35f;

        static bool Grabbable(Body b, Zone z)
        {
            if (!z.Valid) return false;
            if (z.Kind == ZoneKind.Butt) return true; // held in place, like the hips
            if (z.Kind == ZoneKind.Chest) return b.ChestPhys != null;
            // No physics of their own: held in place (dents, feelings; hips sway and hair pulls the head).
            if (z.Kind == ZoneKind.Thigh || z.Kind == ZoneKind.Hip || z.Kind == ZoneKind.Foot || z.Kind == ZoneKind.Crotch || z.Kind == ZoneKind.Head) return true;
            if (z.Kind == ZoneKind.Neck) return neckOn;
            return false;
        }

        static bool neckOn;

        /// <summary>The nearest grabbable zone within reach of the palm (with some slack), or null.</summary>
        static Zone Nearest(Hand h, Body b, float slack, out float gap)
        {
            Zone best = null; gap = float.MaxValue;
            foreach (var z in b.Zones)
            {
                if (!Grabbable(b, z)) continue;
                float dist = Vector3.Distance(h.Center, z.Closest(h.Center));
                float d = dist - z.R - h.Radius;
                if (d > slack) continue;
                // Zones overlap (the big butt sphere reaches over her hips and the top of her thighs). Pick the one
                // whose middle the palm is closest to for its size, so a palm on her thigh or hip takes that, not the butt.
                float rank = dist / Mathf.Max(1e-4f, z.R + h.Radius);
                if (rank < gap) { gap = rank; best = z; }
            }
            return best;
        }

        public static void Update(Hand h, List<Body> live, Settings s)
        {
            if (h.GuidedBy != null)
            {
                // She holds this hand: its grip is hers (no grabs, and VSVRMod2 doesn't see it); fingers half closed around hers.
                h.GripDown = h.GripDown ? h.Grip > LetGoAt : h.Grip > PressAt;
                h.TriggerDown = h.TriggerDown ? h.Trigger > LetGoAt : h.Trigger > PressAt;
                if (!h.IsTest) h.OwnsInput = true;
                h.CurlLimit = 0.55f;
                return;
            }
            bool allowed = s.Enabled.Value && s.Grab.Value;
            neckOn = s.NeckHold.Value;
            bool down = h.GripDown ? h.Grip > LetGoAt : h.Grip > PressAt;
            bool pressed = down && !h.GripDown;
            h.GripDown = down;
            float squeeze = Mathf.Max(Mathf.InverseLerp(PressAt, 1f, h.Grip), h.Trigger);
            float now = Time.unscaledTime;
            // The trigger puts a finger in her (held near an opening); grip is for grabbing.
            bool trig = h.TriggerDown ? h.Trigger > LetGoAt : h.Trigger > PressAt;
            bool trigPressed = trig && !h.TriggerDown;
            h.TriggerDown = trig;

            // The trigger only has to be held when the fingertip reaches an opening (pressing first and then moving in
            // works too), and a resting grip doesn't stop it: in VR both happen all the time.
            bool atHole = false;
            if (h.Held == null && allowed && h.Active) foreach (var b in live) if (NearHole(h, b)) { atHole = true; break; }
            if (atHole && !h.AtHole && !h.IsTest) h.Buzz(0.12f * s.Haptics.Value, 0.03f); // you can feel where it is
            h.AtHole = atHole;
            if (h.Held == null && trigPressed && !atHole && allowed && h.Active && !h.IsTest) MissedFinger(h, live, now);

            if (h.Held != null && h.Held.Finger) UpdateFinger(h, h.Held, allowed, trig, s, now);
            else if (h.Held == null && trig && atHole && TryFinger(h, live, s, now, trigPressed)) { }
            else if (h.Held != null)
            {
                var g = h.Held;
                bool valid = allowed && h.Active && down && g.B.Go != null && g.B.Go.activeInHierarchy && g.Z.Valid && g.Ref != null && Grabbable(g.B, g.Z);
                Vector3 pull = Vector3.zero;
                float max = Mathf.Max(0.002f, s.GrabStretch.Value);
                if (g.Z.Kind == ZoneKind.Chest) max *= 1.5f; // a breast gives further
                bool slipped = false;
                if (valid)
                {
                    pull = h.Center - g.Ref.TransformPoint(g.GraspLocal);
                    if (pull.magnitude > max * 3f + h.Radius) { valid = false; slipped = true; }
                }
                if (!valid) { Release(h, g, s, slipped); }
                else
                {
                    // Soft limit: follows the hand closely at first, then stiffens toward the stretch limit.
                    // A breast follows the hand one to one for the first half of its (wider) limit.
                    float m = pull.magnitude;
                    float follow = m;
                    if (g.Z.Kind == ZoneKind.Chest)
                    {
                        float knee = max * 0.5f;
                        if (m > knee) follow = knee + (max - knee) * (1f - Mathf.Exp(-(m - knee) / (max - knee)));
                    }
                    else follow = max * (1f - Mathf.Exp(-m / max));
                    var soft = m > 1e-5f ? pull / m * follow : Vector3.zero;
                    g.PeakStretch = Mathf.Max(g.PeakStretch, soft.magnitude);
                    g.Stretch = soft.magnitude / max;
                    // Squeezing presses the palm in (the palm normal points out of the palm, into her).
                    var press = h.PalmNormal * (squeeze * 0.01f);
                    g.Pull = soft + press;
                    g.Squeeze = squeeze;
                    if (g.Z.Kind == ZoneKind.Chest) g.Joints = Mathf.Max(g.Joints, g.B.ChestPhys.Hold(g.Z.Left, soft + press * 0.8f));
                    if (now >= h.NextRumble)
                    {
                        h.NextRumble = now + 0.1f;
                        h.Buzz(s.Haptics.Value * (0.04f + 0.22f * squeeze + 0.12f * soft.magnitude / max), 0.12f);
                    }
                }
            }
            else if (pressed && allowed && h.Active)
            {
                foreach (var b in live)
                {
                    float gap;
                    var z = Nearest(h, b, 0.015f, out gap);
                    if (z == null) continue;
                    if (b.GrabBlocked) { h.Buzz(0.3f * s.Haptics.Value, 0.05f); break; } // she just swatted you away
                    var reference = z.Kind == ZoneKind.Butt ? b.HipsBone : z.Kind == ZoneKind.Chest ? (b.ChestBone ?? b.HipsBone) : (b.AnchorBone(z) ?? b.HipsBone);
                    h.Held = new Grab { B = b, Z = z, Ref = reference, GraspLocal = reference.InverseTransformPoint(h.Center), Start = now };
                    Attach(h, h.Held);
                    h.LastSlap = now;
                    h.Buzz(0.25f * s.Haptics.Value, 0.03f);
                    TouchPlugin.Log.LogInfo(string.Format("Grab: {0} hand -> {1} on {2}, {3} on her skin ({4} points).", HandName(h), z.Name, b.Go.name,
                        h.Held.Style, h.Held.Patch != null ? h.Held.Patch.Count : 0));
                    b.OnGrab(z, s);
                    break;
                }
            }

            // Which buttons VSVRMod2 may see.
            if (!h.IsTest)
            {
                bool near = false;
                if (allowed && h.Active)
                    foreach (var b in live) { float gap; if (Nearest(h, b, 0.03f, out gap) != null || NearHole(h, b)) { near = true; break; } }
                if (h.Held != null || near) h.OwnsInput = true;
                else if (h.OwnsInput && h.Grip < 0.3f && h.Trigger < 0.2f) h.OwnsInput = false; // only once both are let go
            }
            // Fingers wrap around her until they touch (Hand.Pose).
            // (Where the drawn hand sits is set later, after her pose is final: PlaceHand.)
            h.CurlLimit = 1f;
        }

        public static void Release(Hand h, Grab g, Settings s, bool slipped)
        {
            h.Held = null;
            h.LastSlap = Time.unscaledTime; // pulling away isn't a slap
            if (g.Finger) { ReleaseFinger(h, g, s, slipped); return; }
            var v = (h.Velocity - g.Z.Vel) * (0.5f * s.ReleaseBounce.Value);
            if (g.B.Go != null)
            {
                if (g.Z.Kind == ZoneKind.Chest && g.B.ChestPhys != null) g.B.ChestPhys.Release(g.Z.Left, Vector3.ClampMagnitude(v, 1.5f));
            }
            h.Buzz(0.12f * s.Haptics.Value, 0.02f);
            TouchPlugin.Log.LogInfo(string.Format("Release: {0} hand let go of {1} after {2:F1} s, stretched up to {3:F1} cm{4}, release speed {5:F2} m/s{6}.",
                HandName(h), g.Z.Name, Time.unscaledTime - g.Start, g.PeakStretch * 100f, slipped ? " (slipped out)" : "", v.magnitude,
                g.Z.Kind == ZoneKind.Chest ? ", chest joints held: " + g.Joints : ""));
        }

        static string HandName(Hand h) { return h.IsTest ? "test" : (h.Left ? "left" : "right"); }
    }

    /// <summary>Hides a hand's grip and trigger from VSVRMod2 while Touch is using them.</summary>
    static class VsvrInput
    {
        internal static Hand[] Hands;

        public static void Install(Harmony harmony)
        {
            var t = AccessTools.TypeByName("VSVRMod2.Controller");
            if (t == null) { TouchPlugin.Log.LogInfo("VSVRMod2 not loaded: nothing to share the grip and trigger with."); return; }
            int n = 0;
            var grips = AccessTools.Method(t, "CountGripsPressed");
            if (grips != null) { harmony.Patch(grips, postfix: new HarmonyMethod(typeof(VsvrInput), "GripsPostfix")); n++; }
            var trig = AccessTools.Method(t, "IsATriggerPressed");
            if (trig != null) { harmony.Patch(trig, postfix: new HarmonyMethod(typeof(VsvrInput), "TriggerPostfix")); n++; }
            TouchPlugin.Log.LogInfo("VSVRMod2 grip/trigger sharing: " + (n == 2 ? "on" : "only " + n + " of 2 checks found") + ".");
        }

        static bool Owned(int i) { return Hands != null && i < Hands.Length && Hands[i].OwnsInput; }
        static InputDevice Dev(int i) { return InputDevices.GetDeviceAtXRNode(i == 0 ? XRNode.LeftHand : XRNode.RightHand); }

        static void GripsPostfix(ref int __result)
        {
            if (!Owned(0) && !Owned(1)) return;
            int n = 0;
            for (int i = 0; i < 2; i++)
            {
                bool b;
                if (!Owned(i) && Dev(i).TryGetFeatureValue(CommonUsages.gripButton, out b) && b) n++;
            }
            __result = n;
        }

        static void TriggerPostfix(ref bool __result)
        {
            if (!Owned(0) && !Owned(1)) return;
            bool any = false;
            for (int i = 0; i < 2; i++)
            {
                float v;
                if (!Owned(i) && Dev(i).TryGetFeatureValue(CommonUsages.trigger, out v) && v > 0.5f) any = true;
            }
            __result = any;
        }
    }
}
