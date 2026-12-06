// Finger in — her openings (found on her mesh), the Anus zone, and how a finger in her feels.
//
//   * Openings: once per model the body mesh is baked and the vertices on her midline between the legs are
//     searched. The lowest one facing down is the perineum; the vagina opening is just in front of it and the anus
//     just behind. Each gets an insertion axis (vagina: up and back, anus: up and forward) and a depth limit.
//     Without usable vertices, fixed spots from the hip bones are used. Kept in hips space.
//     A fit that's clearly off (some poses put the lowest point elsewhere: the perineum too far down, nothing in
//     front of it) is thrown away; the last good one is kept and it's tried again 2 s later.
//   * Trigger held with the fingertip at an opening (no grip) = finger in (index for the anus, middle + ring for
//     her pussy, which needs her bare below). The hand only slides along the axis (GrabLogic.UpdateFinger); the
//     grip curls the finger(s) in her ("come here"), which she likes. Her mouth is a third opening (Mouth.cs).
//   * Slow movement pleases her (moans); fast, or deep right away, makes her flinch and gets her annoyed; holding
//     still lets her get used to it. Her hips push into your hand when she likes it, pull away when she doesn't.
//   * Feet: a held foot follows a pull a little (the leg turns at the hip), and the trigger tickles it.

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Touch
{
    class Hole
    {
        public bool Anal, Mouth;
        public Transform Ref;                  // what it moves with: null = her hips (pussy, anus), her head (mouth)
        public Vector3 PointLocal, AxisLocal; // in Ref's space; the axis points into her
        public float Max;                      // m, how deep a finger may go
        public bool FromMesh;
        public string Name { get { return Mouth ? "mouth" : Anal ? "anus" : "pussy"; } }
    }

    partial class Body
    {
        Hole[] holes;
        int holesKey, badFits;
        float nextHoleCheck;

        public Vector3 LeftDir { get { return left; } }
        public Vector3 Fwd { get { return torsoFwd; } }
        /// <summary>Her size relative to the default girl (hip width 0.154 m).</summary>
        public float Scale { get { return HipWidth > 1e-3f ? HipWidth / 0.154f : 1f; } }
        public bool ClothedBelow { get { return Clothed(); } }

        public Vector3 HoleEntry(Hole h) { return (h.Ref != null ? h.Ref : hips).TransformPoint(h.PointLocal); }
        public Vector3 HoleAxis(Hole h) { return (h.Ref != null ? h.Ref : hips).TransformDirection(h.AxisLocal).normalized; }

        static bool IsBodyMesh(SkinnedMeshRenderer r) { return r.name.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0; }

        /// <summary>Her openings (anus first), found again when her body meshes change. Null before the first pose.</summary>
        public Hole[] Holes()
        {
            if (hips == null || HipWidth <= 1e-3f) return holes;
            if (holes != null && Time.unscaledTime < nextHoleCheck) return holes;
            nextHoleCheck = Time.unscaledTime + 2f;
            var rs = Skin.Renderers(Go);
            var pick = rs.Any(IsBodyMesh) ? rs.Where(IsBodyMesh).ToList() : rs;
            int key = pick.Count;
            foreach (var r in pick) key = key * 31 + r.sharedMesh.GetInstanceID();
            if (holes != null && key == holesKey) return holes;
            Hole[] found;
            try { found = FindHoles(pick); }
            catch (Exception e) { TouchPlugin.Log.LogWarning("Touch: finding her openings failed: " + e.Message); found = FallbackHoles(); }
            if (found != null) { holes = found; holesKey = key; }
            else if (holes == null) holes = FallbackHoles(); // nothing good yet: fixed spots until a fit works
            else nextHoleCheck = Time.unscaledTime + 10f;   // a good fit is kept: try again less often
            return holes;
        }

        // The game's own body (shown when she's stripped or naked): its openings are known
        // vertices, picked from a dump of the mesh (2026-12-05). Her pussy: the slit's walls at its back part (the
        // slit runs ~6 cm from just in front of the perineum); her anus: the middle of its ring, at the rim's depth.
        const int GameBodyVerts = 26600;
        static readonly int[] gamePussy = { 14672, 14673, 14661, 14664 };
        static readonly int[] gameAnusMiddle = { 13472, 13475, 13476, 13478, 13482 };
        static readonly int[] gameAnusRim = { 0, 1, 2, 6, 7, 8, 980, 981, 986, 987, 988, 989, 990, 991, 992, 993, 995, 996, 997, 998, 999,
            13449, 13450, 13451, 13452, 13453, 13454, 13455, 13456, 13457, 13458, 13459, 13460, 13461, 13462, 13463, 13466, 13467, 13468,
            13470, 13474, 14716, 14730, 14731, 14732, 14737 };

        Hole[] GameBodyHoles(List<SkinnedMeshRenderer> pick)
        {
            var r = pick.FirstOrDefault(x => x.name == "Body" && x.sharedMesh != null && x.sharedMesh.vertexCount == GameBodyVerts);
            if (r == null) return null;
            var bake = new Mesh();
            try
            {
                r.BakeMesh(bake);
                var v = bake.vertices;
                if (v.Length != GameBodyVerts) return null;
                var m = Baked.ToWorld(r, bake);
                Func<int[], Vector3> avg = ids => { var sum = Vector3.zero; foreach (var i in ids) sum += m.MultiplyPoint3x4(v[i]); return sum / ids.Length; };
                float k = Scale;
                var pussy = avg(gamePussy);
                var middle = avg(gameAnusMiddle); var rim = avg(gameAnusRim);
                var anusAxis = (torsoUp * 0.8f + torsoFwd * 0.6f).normalized;
                var anus = middle - anusAxis * Vector3.Dot(middle - rim, anusAxis);
                float gap = Vector3.Distance(pussy, anus);
                if (gap < 0.03f * k || gap > 0.11f * k)
                {
                    TouchPlugin.Log.LogInfo(string.Format("Touch openings on {0}: the game body's marked vertices are {1:F3} m apart (expected 0.05-0.07); searching instead.", Go.name, gap));
                    return null;
                }
                TouchPlugin.Log.LogInfo(string.Format("Touch openings on {0} from the game body's marked vertices: pussy {1:F3} m in front of the anus, {2:F3} m lower.",
                    Go.name, Vector3.Dot(pussy - anus, torsoFwd), Vector3.Dot(anus - pussy, torsoUp)));
                return new[]
                {
                    MakeHole(true, anus, anusAxis, 0.055f * k, true),
                    MakeHole(false, pussy, (torsoUp - torsoFwd * 0.45f).normalized, 0.065f * k, true),
                };
            }
            finally { UnityEngine.Object.Destroy(bake); }
        }

        Hole[] FindHoles(List<SkinnedMeshRenderer> pick)
        {
            var game = GameBodyHoles(pick);
            if (game != null) return game;
            float k = Scale;
            var mid = (upperLeg[0].position + upperLeg[1].position) * 0.5f;
            Vector3 up = torsoUp, fwd = torsoFwd, lat = left;
            var pts = new List<Vector3>(); var nrm = new List<Vector3>();
            var set = new HashSet<SkinnedMeshRenderer>(pick);
            Skin.All(Go, r => set.Contains(r), pts, nrm);

            // Her midline between the legs.
            var line = new List<int>();
            for (int i = 0; i < pts.Count; i++)
            {
                var d = pts[i] - mid;
                float x = Vector3.Dot(d, lat), y = Vector3.Dot(d, up), z = Vector3.Dot(d, fwd);
                if (Mathf.Abs(x) < 0.012f * k && y > -0.11f * k && y < 0f && Mathf.Abs(z) < 0.09f * k) line.Add(i);
            }
            int peri = -1; float low = float.MaxValue;
            foreach (var i in line)
            {
                if (Vector3.Dot(nrm[i], -up) < 0.4f) continue;
                float y = Vector3.Dot(pts[i] - mid, up);
                if (y < low) { low = y; peri = i; }
            }
            if (peri < 0 || line.Count < 10)
            {
                TouchPlugin.Log.LogInfo(string.Format("Touch openings on {0}: no midline found in {1} ({2} vertices, {3} on the midline): using fixed spots.",
                    Go.name, string.Join(", ", pick.Select(r => r.name).ToArray()), pts.Count, line.Count));
                return FallbackHoles();
            }
            var P = pts[peri];
            Func<Vector3, Vector3> nearest = q =>
            {
                int best = peri; float bd = float.MaxValue;
                foreach (var i in line) { float dd = (pts[i] - q).sqrMagnitude; if (dd < bd) { bd = dd; best = i; } }
                return pts[best];
            };
            var v = nearest(P + fwd * (0.022f * k));
            var a = nearest(P - fwd * (0.025f * k));
            // Good fits: perineum 5-6 cm below the hip joints, her pussy 2-3 cm in front of it. In some poses the
            // lowest point is somewhere else (9-16 cm down, nothing in front): keep the last good fit then.
            float front = Vector3.Dot(v - P, fwd), back = -Vector3.Dot(a - P, fwd);
            if (-low > 0.085f * k || front < 0.01f * k || back < 0.01f * k)
            {
                if (badFits++ < 5)
                    TouchPlugin.Log.LogInfo(string.Format("Touch openings on {0}: fit rejected (perineum {1:F3} m below the hip joints, pussy {2:F3} m in front, anus {3:F3} m behind); {4}.",
                        Go.name, -low, front, back, holes != null ? "keeping the last good one" : "fixed spots for now"));
                return null;
            }
            if (DumpCrotch) DumpCrotchVertices(pick, P, lat, up, fwd, k, v, a);
            var result = new[]
            {
                MakeHole(true, a, (up * 0.8f + fwd * 0.6f).normalized, 0.055f * k, true),
                MakeHole(false, v, (up - fwd * 0.45f).normalized, 0.065f * k, true),
            };
            TouchPlugin.Log.LogInfo(string.Format("Touch openings on {0} from {1} ({2} vertices, {3} on the midline): perineum {4:F3} m below the hip joints, pussy {5:F3} m in front of it, anus {6:F3} m behind.",
                Go.name, string.Join(", ", pick.Select(r => r.name).ToArray()), pts.Count, line.Count, -low, Vector3.Dot(v - P, fwd), -Vector3.Dot(a - P, fwd)));
            return result;
        }

        /// <summary>Testing (Close-up pictures on): write her vertices around the perineum to a CSV, once per mesh.</summary>
        public static bool DumpCrotch;
        static readonly HashSet<string> dumped = new HashSet<string>();

        void DumpCrotchVertices(List<SkinnedMeshRenderer> pick, Vector3 P, Vector3 lat, Vector3 up, Vector3 fwd, float k, Vector3 pussy, Vector3 anus)
        {
            var bake = new Mesh();
            try
            {
                foreach (var r in pick)
                {
                    var key = Go.name + "_" + r.name + "_" + r.sharedMesh.vertexCount;
                    if (!dumped.Add(key)) continue;
                    r.BakeMesh(bake);
                    var pv = bake.vertices; var pn = bake.normals;
                    var m = Baked.ToWorld(r, bake);
                    var sb = new System.Text.StringBuilder();
                    Func<Vector3, string> f3 = q => { var d = q - P; return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F5},{1:F5},{2:F5}", Vector3.Dot(d, lat), Vector3.Dot(d, up), Vector3.Dot(d, fwd)); };
                    sb.AppendLine("# " + key + " scale " + k.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "; x = her left, y = up, z = forward, m, from the perineum; pussy " + f3(pussy) + "; anus " + f3(anus));
                    sb.AppendLine("i,x,y,z,nx,ny,nz");
                    int n = 0;
                    for (int i = 0; i < pv.Length; i++)
                    {
                        var w = m.MultiplyPoint3x4(pv[i]);
                        if ((w - P).sqrMagnitude > 0.07f * k * 0.07f * k) continue;
                        var nw = m.MultiplyVector(pn[i]).normalized;
                        sb.AppendLine(i + "," + f3(w) + "," + string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F3},{1:F3},{2:F3}", Vector3.Dot(nw, lat), Vector3.Dot(nw, up), Vector3.Dot(nw, fwd)));
                        n++;
                    }
                    var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "TouchShots");
                    System.IO.Directory.CreateDirectory(dir);
                    var path = System.IO.Path.Combine(dir, "crotch_" + key + ".csv");
                    System.IO.File.WriteAllText(path, sb.ToString());
                    TouchPlugin.Log.LogInfo("Crotch dump: " + n + " vertices to " + path);
                }
            }
            catch (Exception e) { TouchPlugin.Log.LogWarning("Crotch dump failed: " + e.Message); }
            finally { UnityEngine.Object.Destroy(bake); }
        }

        Hole[] FallbackHoles()
        {
            float k = Scale;
            var mid = (upperLeg[0].position + upperLeg[1].position) * 0.5f;
            return new[]
            {
                MakeHole(true, mid - torsoUp * (0.06f * k) - torsoFwd * (0.045f * k), (torsoUp * 0.8f + torsoFwd * 0.6f).normalized, 0.055f * k, false),
                MakeHole(false, mid - torsoUp * (0.07f * k) + torsoFwd * (0.02f * k), (torsoUp - torsoFwd * 0.45f).normalized, 0.065f * k, false),
            };
        }

        Hole MakeHole(bool anal, Vector3 at, Vector3 axis, float max, bool mesh)
        {
            return new Hole { Anal = anal, PointLocal = hips.InverseTransformPoint(at), AxisLocal = hips.InverseTransformDirection(axis), Max = max, FromMesh = mesh };
        }

        /// <summary>The Anus zone: a small sphere on the opening. From PlacePart.</summary>
        void PlaceAnus(Zone z, float s)
        {
            var hs = Holes();
            var h = hs != null ? hs.FirstOrDefault(x => x.Anal) : null;
            if (h == null) { z.Valid = false; return; }
            var axis = HoleAxis(h);
            z.A = z.B = HoleEntry(h) - axis * (0.05f * s);
            z.R = 0.10f * s;
            z.Out = -axis;
        }

        // --- A finger in her ------------------------------------------------------------------------------------

        float lastFingerFlinch = -10f;

        /// <summary>Feelings of a finger in her, instead of the general holding ones. From Feel.</summary>
        void FeelFinger(Grab g, Hand h, Settings s, ref float he, ref float ha)
        {
            if (g.Hole.Mouth) { FeelMouth(g, h, s, ref he, ref ha); return; }
            float now = Time.unscaledTime, dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float depth = g.Hole.Max > 0f ? Mathf.Clamp01(g.Depth / g.Hole.Max) : 0f;
            float speed = Mathf.Abs(g.DepthSpeed) / Mathf.Max(0.3f, Scale);
            float kinky = Personality("Kinky");
            bool fresh = now - g.Start < 4f;
            // Deep right away only counts while still pushing: held still, she gets used to it even deep.
            bool rough = speed > 0.17f || (depth > 0.6f && g.Used < 0.25f && fresh && speed > 0.03f);
            // She gets used to it while you go slowly (fastest while you hold still).
            if (rough) g.Used = Mathf.Max(0f, g.Used - dt * 0.6f);
            else g.Used = Mathf.Min(1f, g.Used + dt * (speed < 0.02f ? 0.25f : 0.12f));
            // Curling the finger(s) in her ("come here") counts as moving, and pleases her more in her pussy.
            float curling = Mathf.Clamp01(Mathf.Abs(g.HookSpeed) / 3f) * Mathf.Clamp01(depth * 3f);
            float motion = Mathf.Clamp01(speed / 0.08f + curling * (g.Hole.Anal ? 0.6f : 1.2f));
            float take = g.Hole.Anal ? (0.3f + 0.7f * g.Used) * (0.6f + 0.7f * kinky) : 0.6f + 0.4f * g.Used;
            he = (0.05f + 0.12f * motion + 0.06f * depth) * take;
            ha = 0.015f;
            if (rough) { ha += 0.35f; he *= 0.3f; }
            else if (depth > 0.5f && g.Used < 0.3f) ha += 0.08f * (g.Hole.Anal ? 1.5f - kinky : 1f);

            if (g.Depth > 0.004f && !g.Inside)
            {
                g.Inside = true;
                Voice(s, new[] { "ASMRGasp", "Uhhh" }, 1f, true);
            }
            else if (g.Depth < 0.002f) g.Inside = false;

            if (rough && now - lastFingerFlinch > 1.5f)
            {
                lastFingerFlinch = now;
                var axis = HoleAxis(g.Hole);
                torsoSpeed -= Vector3.Cross(torsoUp, axis) * 5f * Mathf.Max(0.3f, s.Flinch.Value) * (2f * Mathf.PI * 2.6f);
                Voice(s, new[] { "ASMRGasp", "Uhhh" }, 1f, true);
                Look("Surprised", 0.8f, s);
            }
            else if (g.Inside && !rough && motion > 0.15f)
                Voice(s, new[] { "MuffledMoan", "MuffledMoan", "ASMRMmmm", "Uhhh", "Hmmmmm" }, 0.45f + 0.35f * motion);
            else if (g.Inside && motion <= 0.15f)
                Voice(s, new[] { "Hmmmmm", "ASMRMmmm" }, 0.15f);

            // Her hips push into your hand when she likes it, and pull away when she doesn't.
            var into = HoleAxis(g.Hole);
            float want = Mathf.Clamp(Enjoy - Annoy * 1.5f, -1f, 1f);
            hipPull += -into * (0.012f * want) + (want > 0.3f ? -into * (0.006f * Mathf.Sin(now * 2.4f) * want) : Vector3.zero);
        }

        // --- Feet held ------------------------------------------------------------------------------------------

        readonly Vector3[] footPull = new Vector3[2], footPullS = new Vector3[2];

        /// <summary>A held foot: the pull lifts it a little, the trigger tickles it. From FeelHold.</summary>
        void FeelFoot(Grab g, Hand h, Settings s, ref float he, ref float ha)
        {
            int i = g.Z.Left ? 0 : 1;
            footPull[i] = g.Pull;
            if (h.Trigger > 0.3f)
            {
                tickle += Time.unscaledDeltaTime * 1.5f;
                he += 0.03f;
                float now = Time.unscaledTime;
                if (now - lastFootFlinch[i] > 1.2f)
                {
                    lastFootFlinch[i] = now;
                    FootFlinch(i, h.DrawCenter, s);
                    Giggle(s, g.Z, h);
                }
            }
            else he += 0.03f;
            ha += 0.08f * g.Stretch; // she resists a hard pull
        }

        void SmoothFeet(float k)
        {
            for (int i = 0; i < 2; i++) { footPullS[i] = Vector3.Lerp(footPullS[i], footPull[i], k); footPull[i] = Vector3.zero; }
        }

        /// <summary>The leg turns at the hip so the foot follows the pull (partly: she resists). From ApplyParts.</summary>
        void ApplyFootPull()
        {
            for (int i = 0; i < 2; i++)
            {
                if (footPullS[i].sqrMagnitude < 1e-7f || upperLeg[i] == null || foot[i] == null) continue;
                var arm = foot[i].position - upperLeg[i].position;
                float l2 = arm.sqrMagnitude;
                if (l2 < 1e-4f) continue;
                var rot = Vector3.Cross(arm, footPullS[i] * 0.6f) / l2 * Mathf.Rad2Deg;
                Rotate(upperLeg[i], Vector3.ClampMagnitude(rot, 14f));
            }
        }
    }
}
