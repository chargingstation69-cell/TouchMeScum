// Marks — what touching her looks like on the skin (Phase 2):
//   * finger dents while a hand holds her, under each finger pad that touches her (Hand.Pose) and a shallow
//     palm, deeper with squeeze;
//   * a ripple where a slap lands (a quick dent, then a ring spreading out);
//   * a red handprint after a slap, fading over "Handprint fade time".
//
// Drawn by ModelShaders' FX shaders (Shaders\FxTouch.cginc), which read global shader arrays sent here every
// frame, so neither plugin depends on the other. With ModelShaders' Look = Off (the game's own shaders) none
// of this shows. Points are kept in a bone's space so marks stay put on
// her as she moves.

using System.Collections.Generic;
using UnityEngine;

namespace Touch
{
    static class Marks
    {
        const int Max = 32;               // must match FX_TOUCH_MAX in FxTouch.cginc
        const int MaxRipples = 4, MaxPrints = 8;
        const float RippleLife = 0.9f;
        const int KindDent = 1, KindRipple = 2, KindPrint = 3;

        static readonly Vector4[] P = new Vector4[Max], D = new Vector4[Max], E = new Vector4[Max], F = new Vector4[Max];
        static int count, lastCount = -1, logs;
        static readonly int idP = Shader.PropertyToID("_Fx_TouchP"), idD = Shader.PropertyToID("_Fx_TouchD"),
            idE = Shader.PropertyToID("_Fx_TouchE"), idF = Shader.PropertyToID("_Fx_TouchF"), idCount = Shader.PropertyToID("_Fx_TouchCount");

        /// <summary>A spot on her skin with a direction into her and a finger direction, moving with a bone.</summary>
        class Stuck
        {
            public Body B; public Zone Z; public Transform Bone;
            public Vector3 Local, DirLocal, FingerLocal;

            public static Stuck At(Body b, Zone z, Vector3 pos, Vector3 dir, Vector3 finger)
            {
                var bone = b.AnchorBone(z);
                if (bone == null) return null;
                return new Stuck
                {
                    B = b, Z = z, Bone = bone,
                    Local = bone.InverseTransformPoint(pos - b.SkinShift(z)),
                    DirLocal = bone.InverseTransformDirection(dir),
                    FingerLocal = bone.InverseTransformDirection(finger),
                };
            }

            public bool World(out Vector3 pos, out Vector3 dir, out Vector3 finger)
            {
                pos = dir = finger = Vector3.zero;
                if (Bone == null || B.Go == null || !B.Go.activeInHierarchy) return false;
                pos = Bone.TransformPoint(Local) + B.SkinShift(Z);
                dir = Bone.TransformDirection(DirLocal).normalized;
                finger = Bone.TransformDirection(FingerLocal).normalized;
                return true;
            }
        }

        class Mark { public Stuck S; public float Start, Strength, Size, Thumb; }
        static readonly List<Mark> ripples = new List<Mark>(), prints = new List<Mark>();

        // Finger dents of one hand, kept after letting go while they spring back.
        class Dents
        {
            public Transform Ref;
            public readonly Vector3[] Local = new Vector3[Pad.Length], DirLocal = new Vector3[Pad.Length];
            public readonly float[] On = new float[Pad.Length]; // each pad eases in when it touches, out when it lifts
            public float Depth, Scale, Amount;
        }
        static readonly Dictionary<Hand, Dents> dents = new Dictionary<Hand, Dents>();

        // Per finger pad (Hand.Pads order: index, middle, ring, little, thumb, palm), in a 4 cm hand:
        // x = dent radius, y = share of the depth. The pads themselves come from the posed fingers.
        static readonly Vector2[] Pad =
        {
            new Vector2(0.011f, 1f),    // index
            new Vector2(0.011f, 1f),    // middle
            new Vector2(0.011f, 1f),    // ring
            new Vector2(0.010f, 0.9f),  // little
            new Vector2(0.012f, 0.9f),  // thumb
            new Vector2(0.032f, 0.3f),  // palm
        };

        static bool Soft(ZoneKind k) { return k == ZoneKind.Butt || k == ZoneKind.Chest || k == ZoneKind.Thigh || k == ZoneKind.Belly || k == ZoneKind.Cheek || k == ZoneKind.Hip; }

        /// <summary>A slap landed: ripple and handprint. into = direction into her at the contact (unit), t = strength 0-1.</summary>
        public static void Slap(Body b, Zone z, Hand h, Vector3 into, float t, Settings s)
        {
            if (!Soft(z.Kind)) return;
            float now = Time.unscaledTime;
            float k = h.Radius / 0.04f;
            var finger = Vector3.ProjectOnPlane(h.Rotation * Vector3.forward, into);
            if (finger.sqrMagnitude < 1e-4f) finger = Vector3.ProjectOnPlane(h.Rotation * Vector3.up, into);
            finger.Normalize();

            if (s.Ripple.Value > 0f)
            {
                var st = Stuck.At(b, z, h.Center, into, finger);
                if (st != null)
                {
                    bool small = z.Kind == ZoneKind.Cheek;
                    ripples.Add(new Mark { S = st, Start = now, Size = (small ? 0.06f : 0.12f) * k, Strength = (0.0015f + 0.0035f * t) * s.Ripple.Value * (small ? 0.4f : 1f) });
                    if (ripples.Count > MaxRipples) ripples.RemoveAt(0);
                }
            }
            if (s.Prints.Value && s.PrintStrength.Value > 0f)
            {
                var st = Stuck.At(b, z, h.Center, into, finger);
                if (st != null)
                {
                    // Which side of the finger line the thumb is on (left and right hands are mirror images).
                    float thumb = Vector3.Dot(h.Rotation * Vector3.up, Vector3.Cross(into, finger)) >= 0f ? 1f : -1f;
                    prints.Add(new Mark { S = st, Start = now, Size = k, Thumb = thumb, Strength = Mathf.Lerp(0.35f, 1f, t) * s.PrintStrength.Value });
                    if (prints.Count > MaxPrints) prints.RemoveAt(0);
                }
            }
        }

        /// <summary>Send this frame's marks to the shaders. Call after grabs and slaps are handled.</summary>
        public static void Push(IEnumerable<Hand> hands, Settings s)
        {
            count = 0;
            float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
            bool on = s.Enabled.Value;

            // Finger dents of holding hands.
            foreach (var h in hands)
            {
                Dents d;
                dents.TryGetValue(h, out d);
                var g = h.Held;
                if (on && g != null && g.Ref != null && !g.Finger && s.DentDepth.Value > 0f)
                {
                    if (d == null) dents[h] = d = new Dents();
                    float k = h.Radius / 0.04f;
                    // The pads are posed around the drawn hand. Once it's snapped onto her they're on her skin already;
                    // until then they're moved to where the flesh under the controller is (pulled by Pull).
                    var spot = g.Ref.TransformPoint(g.GraspLocal) + g.Pull;
                    var move = (spot - h.Center) * (1f - h.SnapWeight);
                    d.Ref = g.Ref;
                    for (int i = 0; i < Pad.Length; i++)
                    {
                        d.Local[i] = g.Ref.InverseTransformPoint(h.Pads[i] + move);
                        d.DirLocal[i] = g.Ref.InverseTransformDirection(h.PadInto[i]);
                        d.On[i] = Mathf.MoveTowards(d.On[i], h.PadTouch[i] ? 1f : 0f, dt / 0.08f);
                    }
                    d.Scale = k;
                    d.Depth = (0.003f + 0.005f * g.Squeeze) * k * s.DentDepth.Value;
                    d.Amount = Mathf.MoveTowards(d.Amount, 1f, dt / 0.08f);
                }
                else if (d != null) d.Amount = Mathf.MoveTowards(d.Amount, 0f, dt / 0.25f); // springs back after letting go
                if (d == null || d.Amount <= 0f || d.Ref == null) continue;

                float ease = d.Amount * d.Amount * (3f - 2f * d.Amount);
                for (int i = 0; i < Pad.Length && count < Max; i++)
                {
                    if (d.On[i] <= 0f) continue;
                    var dir = d.Ref.TransformDirection(d.DirLocal[i]).normalized;
                    Add(d.Ref.TransformPoint(d.Local[i]), Pad[i].x * d.Scale, dir, KindDent, new Vector4(d.Depth * Pad[i].y * ease * d.On[i], 0f, 0f, 0f), Vector4.zero);
                }
            }

            // Slap ripples.
            for (int i = ripples.Count - 1; i >= 0; i--)
            {
                var m = ripples[i];
                Vector3 pos, dir, finger;
                float age = now - m.Start;
                if (!on || age > RippleLife || !m.S.World(out pos, out dir, out finger)) { ripples.RemoveAt(i); continue; }
                if (count < Max) Add(pos, m.Size, dir, KindRipple, new Vector4(m.Strength, age, 0f, 0f), Vector4.zero);
            }

            // Handprints: come up over a moment, then fade.
            float fade = Mathf.Max(1f, s.PrintFade.Value);
            for (int i = prints.Count - 1; i >= 0; i--)
            {
                var m = prints[i];
                Vector3 pos, dir, finger;
                float age = now - m.Start;
                if (!s.Prints.Value || age > fade || m.S.B.Go == null) { prints.RemoveAt(i); continue; }
                if (!m.S.World(out pos, out dir, out finger)) continue; // hidden for now: keep it
                float a = m.Strength * Mathf.Clamp01(age / 0.25f) * Mathf.SmoothStep(1f, 0f, age / fade);
                if (count < Max) Add(pos, m.Size, dir, KindPrint, new Vector4(a, age, 0f, 0f), new Vector4(finger.x, finger.y, finger.z, m.Thumb));
            }

            if (count > 0 && lastCount <= 0 && logs < 6)
            {
                logs++;
                TouchPlugin.Log.LogInfo("Touch marks on: " + Summary() + ".");
            }
            if (count > 0 || lastCount != 0)
            {
                // Always the full length: Unity fixes a global array's size the first time it is set.
                Shader.SetGlobalVectorArray(idP, P);
                Shader.SetGlobalVectorArray(idD, D);
                Shader.SetGlobalVectorArray(idE, E);
                Shader.SetGlobalVectorArray(idF, F);
                Shader.SetGlobalFloat(idCount, count);
                lastCount = count;
            }
        }

        static void Add(Vector3 pos, float size, Vector3 dir, int kind, Vector4 e, Vector4 f)
        {
            P[count] = new Vector4(pos.x, pos.y, pos.z, size);
            D[count] = new Vector4(dir.x, dir.y, dir.z, kind);
            E[count] = e;
            F[count] = f;
            count++;
        }

        public static void Clear()
        {
            ripples.Clear(); prints.Clear(); dents.Clear();
            Shader.SetGlobalFloat(idCount, 0f);
            lastCount = 0;
        }

        /// <summary>For the log: how many of each are showing.</summary>
        public static string Summary() { return string.Format("{0} entries ({1} ripples, {2} handprints)", count, ripples.Count, prints.Count); }
    }
}
