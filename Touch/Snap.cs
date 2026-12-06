// Snap — the drawn hand sits on her while holding, and a finger can go in her.
//
//   * Attach (on grab): her skin around the palm is sampled (Skin.Sample) in the space of the bone that skin moves
//     with (a breast's bust bone, her hips, a thigh, a foot...). The drawn hand snaps onto the nearest point
//     (Hand.Pose eases it in over 0.1 s), palm facing into her, and stays on that spot as she moves. The
//     controller itself still pulls (Grab.Pull); past the stretch limit the grip slips (GrabLogic.Update).
//   * Fingers: wrapped across a foot, thigh or neck (around it, on the side you took it), cupped on her crotch
//     pointing down along her, a fist in her hair, wrapped elsewhere.
//   * TryFinger (trigger pressed with the fingertip near an opening, no grip): a finger in her: the index in her
//     anus or mouth, middle and ring together in her pussy. The hand turns so the finger lies along the opening's
//     axis with the palm toward her front (pussy, anus; in her mouth toward the lip it hooks), and only slides along
//     it (UpdateFinger), up to the depth limit; moving the controller off to the side or back out pulls it out, as
//     does letting go of the trigger. The grip curls the finger in her (a "come here" curl; in her mouth, a hook).
//   * PlaceHand runs after her reactions are applied (the final pose of the frame), right before Hand.Pose.

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Touch
{
    static partial class GrabLogic
    {
        static int sampleFails;

        /// <summary>A grab just started: find where on her skin the hand goes and how it's posed.</summary>
        static void Attach(Hand h, Grab g)
        {
            var b = g.B; var z = g.Z;
            g.SkinRef = b.AnchorBone(z) ?? g.Ref;
            g.Style = z.Kind == ZoneKind.Crotch ? HandStyle.Cup : z.Kind == ZoneKind.Head ? HandStyle.Fist : HandStyle.Wrap;
            g.ShiftAtGrab = b.SkinShift(z);
            float k = b.Scale;
            var query = h.Center + h.PalmNormal * (0.012f * h.Size); // the palm's surface
            if (z.Kind == ZoneKind.Crotch)
            {
                // Her mound, just above the opening: the palm cups there whatever angle you came in at.
                var hs = b.Holes();
                var v = hs != null ? hs.FirstOrDefault(x => !x.Anal) : null;
                if (v != null) query = b.HoleEntry(v) + b.Up * (0.035f * k) + b.Fwd * (0.015f * k);
            }
            Skin.Patch patch = null;
            try { patch = Skin.Sample(b.Go, query, 0.11f * k + 0.03f, g.SkinRef); }
            catch (Exception e) { if (sampleFails++ < 3) TouchPlugin.Log.LogWarning("Touch: sampling her skin failed: " + e.Message); }
            Vector3 at, n;
            if (patch == null || patch.Count < 8 || !patch.Nearest(query, Vector3.zero, out at, out n))
            {
                // No mesh to go by: the zone's own surface.
                patch = null;
                var c = z.Closest(h.Center); var d = h.Center - c;
                n = d.sqrMagnitude > 1e-8f ? d.normalized : z.Out;
                at = c + n * z.R;
            }
            var ctrlFwd = h.Rotation * Vector3.forward;
            Vector3 fwd;
            switch (z.Kind)
            {
                case ZoneKind.Foot:
                case ZoneKind.Thigh:
                case ZoneKind.Neck:
                    {
                        // Across the limb, so the fingers wrap around it; the way the controller points picks which way round.
                        var axis = z.B - z.A;
                        fwd = axis.sqrMagnitude > 1e-8f ? Vector3.Cross(n, axis.normalized) : ctrlFwd;
                        if (Vector3.Dot(fwd, ctrlFwd) < 0f) fwd = -fwd;
                        break;
                    }
                case ZoneKind.Crotch: fwd = -b.Up; break; // fingers down along her
                default: fwd = ctrlFwd; break;
            }
            fwd = Vector3.ProjectOnPlane(fwd, n);
            if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.ProjectOnPlane(ctrlFwd, n);
            g.Patch = patch;
            g.AttachLocal = g.SkinRef.InverseTransformPoint(at);
            g.NormalLocal = g.SkinRef.InverseTransformDirection(n);
            g.FwdLocal = g.SkinRef.InverseTransformDirection(fwd.normalized);
        }

        /// <summary>Where the drawn hand goes this frame (after her final pose), and how its fingers are posed.</summary>
        public static void PlaceHand(Hand h)
        {
            var g = h.Held;
            if (g == null || !h.Active || g.B.Go == null || (g.SkinRef == null && !g.Finger))
            {
                h.SnapOn = false; h.Patch = null; h.Style = HandStyle.Free; h.Wiggle = false;
                return;
            }
            var b = g.B;
            h.SnapOn = true;
            if (g.Finger)
            {
                if (b.HipsBone == null) { h.SnapOn = false; return; }
                var entry = b.HoleEntry(g.Hole); var axis = b.HoleAxis(g.Hole);
                // The finger lies along the axis, slid in to the depth, the palm toward her front (her mouth: toward
                // the lip it hooks); the controller's own roll doesn't matter.
                var tipAt = entry + axis * g.Depth;
                var palmTo = b.Fwd;
                var tipLocal = h.TipLocalOf(g.Digit);
                // In her mouth the curled fingertip goes where the finger hooks; inside her a curl stays small.
                // (her body has no inside: a deeper curl comes out through her front, as seen at 0.45)
                h.HookMax = g.Hole.Mouth ? 1f : 0.15f;
                if (g.Hole.Mouth) { b.MouthHand(g, ref tipAt, out palmTo); tipLocal = h.CurledTipLocal(g.Hook); }
                palmTo = Vector3.ProjectOnPlane(palmTo, axis);
                if (palmTo.sqrMagnitude < 1e-6f) palmTo = Vector3.ProjectOnPlane(h.PalmNormal, axis);
                var rot = h.PalmOnto(palmTo.normalized, axis);
                rot = Quaternion.FromToRotation(rot * h.DirLocalOf(g.Digit), axis) * rot;
                h.SnapRot = rot;
                h.SnapPos = tipAt - rot * (tipLocal * h.Size);
                h.Patch = null;
                h.Style = g.Digit == 1 ? HandStyle.PointMiddle : HandStyle.Point;
                h.Hook = g.Hook;
                h.Wiggle = false;
                LogSnap(h, g);
                return;
            }
            var shift = b.SkinShift(g.Z) - g.ShiftAtGrab;
            var at = g.SkinRef.TransformPoint(g.AttachLocal) + shift;
            var n = g.SkinRef.TransformDirection(g.NormalLocal).normalized;
            h.SnapRot = h.PalmOnto(-n, g.SkinRef.TransformDirection(g.FwdLocal));
            h.SnapPos = at + n * (0.013f * h.Size);
            h.Patch = g.Patch;
            h.PatchShift = shift;
            if (g.Patch == null) h.SurfaceShift = Vector3.zero; // snapped onto the zone itself
            h.Style = g.Style;
            h.Wiggle = g.Z.Kind == ZoneKind.Foot && h.Trigger > 0.3f;
            LogSnap(h, g);
        }

        static int snapLogs;

        /// <summary>Once per grab (the first few): where the drawn hand went, and whether the camera can see it.</summary>
        static void LogSnap(Hand h, Grab g)
        {
            if (g.SnapLogged || snapLogs >= 12) return;
            g.SnapLogged = true; snapLogs++;
            // Which enabled cameras draw the hand's layer (Camera.main isn't always the one that draws her), and
            // whether the hand is in their view.
            var seen = new List<string>();
            foreach (var cam in Camera.allCameras)
            {
                if (cam == null || !cam.enabled || (cam.cullingMask & (1 << h.Layer)) == 0) continue;
                var vp = cam.WorldToViewportPoint(h.SnapPos);
                bool inView = vp.z > cam.nearClipPlane && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f;
                seen.Add(string.Format("{0} ({1:F2} m away, {2}, near clip {3:F2})", cam.name, vp.z, inView ? "in view" : vp.z <= cam.nearClipPlane ? "behind or too close" : "off screen", cam.nearClipPlane));
            }
            TouchPlugin.Log.LogInfo(string.Format("Snap: {0} hand on {1} {2:F3} m from the controller's palm, layer {3}, drawn by {4}.",
                HandName(h), g.Z.Name, Vector3.Distance(h.Center, h.SnapPos), h.Layer, seen.Count > 0 ? string.Join("; ", seen.ToArray()) : "NO enabled camera"));
        }

        // --- A finger in her ----------------------------------------------------------------------------------------

        static float nextClothedLog;

        /// <summary>Is the fingertip near one of her openings (where the trigger would put a finger in)?</summary>
        static bool AtHole(Hand h, Body b, Hole hole, out float dist)
        {
            float k = b.Scale;
            var entry = b.HoleEntry(hole); var axis = b.HoleAxis(hole);
            var off = h.PointTip(DigitFor(hole)) - entry;
            float along = Vector3.Dot(off, axis);
            float lat = (off - axis * along).magnitude;
            dist = off.magnitude;
            // Anywhere just outside or at the opening; the hand is turned onto its axis, so the angle doesn't matter.
            // Her mouth is smaller and has her nose and chin around it: closer in.
            if (hole.Mouth) return along >= -0.03f * k && along <= 0.02f * k && lat <= 0.025f * k;
            return along >= -0.05f * k && along <= 0.03f * k && lat <= 0.04f * k;
        }

        /// <summary>Which fingers go in: middle and ring in her pussy, the index in her anus or mouth.</summary>
        static int DigitFor(Hole hole) { return !hole.Anal && !hole.Mouth ? 1 : 0; }

        /// <summary>Her openings a finger can go in: pussy and anus (when found), and her mouth.</summary>
        static IEnumerable<Hole> FingerHoles(Body b)
        {
            var hs = b.HipsBone != null ? b.Holes() : null;
            if (hs != null) foreach (var x in hs) yield return x;
            var m = b.MouthHole();
            if (m != null) yield return m;
        }

        static bool NearHole(Hand h, Body b)
        {
            float d;
            foreach (var hole in FingerHoles(b)) if (AtHole(h, b, hole, out d)) return true;
            return false;
        }

        /// <summary>Trigger pressed: is the fingertip at one of her openings? Then a finger goes in.</summary>
        static bool TryFinger(Hand h, List<Body> live, Settings s, float now)
        {
            Body best = null; Hole bestHole = null; float bestD = float.MaxValue;
            foreach (var b in live)
            {
                foreach (var hole in FingerHoles(b))
                {
                    float d;
                    if (!AtHole(h, b, hole, out d)) continue;
                    if (!hole.Anal && !hole.Mouth && b.ClothedBelow)
                    {
                        if (now >= nextClothedLog) { nextClothedLog = now + 10f; TouchPlugin.Log.LogInfo("Finger: she has clothes on below, so her pussy can only be cupped (grip) and rubbed (trigger) through them."); }
                        continue;
                    }
                    if (d < bestD) { bestD = d; best = b; bestHole = hole; }
                }
            }
            if (best == null) return false;
            var kind = bestHole.Mouth ? ZoneKind.Mouth : bestHole.Anal ? ZoneKind.Anus : ZoneKind.Crotch;
            var zone = best.Zones.FirstOrDefault(z => z.Valid && z.Kind == kind);
            if (zone == null) return false;
            if (best.GrabBlocked) { h.Buzz(0.3f * s.Haptics.Value, 0.05f); return true; }
            int digit = DigitFor(bestHole);
            var reference = bestHole.Mouth ? best.HeadBone : best.HipsBone;
            if (reference == null) return false;
            h.Held = new Grab
            {
                B = best, Z = zone, Ref = reference, SkinRef = reference, GraspLocal = reference.InverseTransformPoint(h.Center), Start = now,
                Finger = true, Digit = digit, Hole = bestHole, Style = digit == 1 ? HandStyle.PointMiddle : HandStyle.Point,
            };
            h.LastSlap = now;
            h.Buzz(0.2f * s.Haptics.Value, 0.03f);
            TouchPlugin.Log.LogInfo(string.Format("Finger: {0} hand at her {1} on {2} ({3}){4}, up to {5:F1} cm.", HandName(h), bestHole.Name, best.Go.name,
                digit == 1 ? "middle and ring fingers" : "index finger", bestHole.FromMesh ? "" : " (opening placed from her bones)", bestHole.Max * 100f));
            best.OnGrab(zone, s);
            return true;
        }

        /// <summary>A finger in her: slides along the opening's axis after the controller; out when let go or moved away.</summary>
        static void UpdateFinger(Hand h, Grab g, bool allowed, bool down, Settings s, float now)
        {
            var b = g.B;
            bool pussy = !g.Hole.Anal && !g.Hole.Mouth;
            bool valid = allowed && h.Active && down && b.Go != null && b.Go.activeInHierarchy && b.HipsBone != null && !(pussy && b.ClothedBelow)
                && (!g.Hole.Mouth || b.HeadBone != null);
            if (!valid) { Release(h, g, s, false); return; }
            float k = b.Scale;
            float dt = Mathf.Max(1e-4f, Time.unscaledDeltaTime);
            // The grip curls the finger in her.
            float prevHook = g.Hook;
            g.Hook = Mathf.MoveTowards(g.Hook, Mathf.InverseLerp(0.15f, 0.9f, h.Grip), dt / 0.15f);
            g.HookSpeed = Mathf.Lerp(g.HookSpeed, (g.Hook - prevHook) / dt, 1f - Mathf.Exp(-dt / 0.1f));

            var entry = b.HoleEntry(g.Hole); var axis = b.HoleAxis(g.Hole);
            var off = h.PointTip(g.Digit) - entry;
            float along = Vector3.Dot(off, axis);
            float lat = (off - axis * along).magnitude;
            float prev = g.Depth;
            if (g.Hole.Mouth)
            {
                // In her mouth: slides along her lips too, and hooks (Mouth.cs).
                if (!b.MouthFinger(h, g, s, dt)) { Release(h, g, s, true); return; }
                if (!g.Hooked) g.Depth = Mathf.MoveTowards(g.Depth, Mathf.Clamp(along, 0f, g.Hole.Max), 0.35f * dt);
            }
            else
            {
                if (along < -0.05f * k || lat > 0.07f * k) { Release(h, g, s, true); return; }
                g.Depth = Mathf.MoveTowards(g.Depth, Mathf.Clamp(along, 0f, g.Hole.Max), 0.35f * dt);
                g.Stretch = Mathf.Clamp01(lat / (0.07f * k));
            }
            g.DepthSpeed = Mathf.Lerp(g.DepthSpeed, (g.Depth - prev) / dt, 1f - Mathf.Exp(-dt / 0.1f));
            g.PeakDepth = Mathf.Max(g.PeakDepth, g.Depth);
            g.Pull = Vector3.zero;
            g.Squeeze = 0f;
            if (now >= h.NextRumble)
            {
                h.NextRumble = now + 0.1f;
                h.Buzz(s.Haptics.Value * (0.03f + 0.15f * Mathf.Clamp01(Mathf.Abs(g.DepthSpeed) / 0.15f) + 0.05f * g.Depth / Mathf.Max(0.01f, g.Hole.Max)
                    + 0.06f * Mathf.Clamp01(Mathf.Abs(g.HookSpeed) / 3f) + (g.Hooked ? 0.12f * g.Stretch : 0f)), 0.1f);
            }
        }

        static void ReleaseFinger(Hand h, Grab g, Settings s, bool slipped)
        {
            h.Buzz(0.1f * s.Haptics.Value, 0.02f);
            TouchPlugin.Log.LogInfo(string.Format("Finger out: {0} hand out of her {1} after {2:F1} s, up to {3:F1} cm deep{4}{8}; she got {5:F0}% used to it, enjoy {6:F2}, annoy {7:F2}.",
                HandName(h), g.Hole.Name, Time.unscaledTime - g.Start, g.PeakDepth * 100f, slipped ? " (pulled out)" : "", g.Used * 100f, g.B.Enjoy, g.B.Annoy,
                g.Hole.Mouth && g.PeakStretchM > 0f ? string.Format(", her mouth stretched up to {0:F1} cm", g.PeakStretchM * 100f) : ""));
        }
    }
}
