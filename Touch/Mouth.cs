// Mouth — a finger in her mouth, hooking a corner (or a lip) and stretching it (Phase 3+).
//
//   * Her mouth is found on her face mesh ("Face"): with all its blend shapes at zero, the vertices her mouth-open
//     shape (VRoid's Fcl_MTH_A) moves most are her lower lip and jaw; the top of them on her midline is where her
//     lips meet, the outermost skin it moves at that height her mouth corners. Kept in head space as a third
//     opening (Hole.Mouth), with a small Mouth zone on it (a finger in needs Intimate; a palm on her mouth is just a
//     touch). No face mesh or no "A" shape: placed from her eyes, and no stretch.
//   * Trigger at her lips = your index finger in her mouth (GrabLogic.TryFinger); she opens a little, more the
//     deeper it goes. Moving sideways slides it along her lips toward a corner.
//   * Grip = the finger curls into a hook. Hooked, pulling stretches what it hooks: a mouth corner out to the side
//     (and down), in the middle her lower lip down (or upper lip up), softly limited ("Mouth stretch": 2.5 cm at 1);
//     her head follows the pull a little. Pulled far past the limit, the finger slips off.
//   * Blend shapes added to her face mesh, in place (as Lips.cs does on her body): Touch_mouth_<SideL|DownL|SideR|
//     DownR|LowerDown|UpperUp>, built at 1.5x. A corner pulled out also parts her lips a little there, so the inside
//     of her mouth shows; the inside of her mouth follows at half, her eyes and brows not at all.
//   * Her jaw (the "A" shape) is set to at least what the game has it at while a finger is at or in her mouth.
//   * She minds it unless she's kinky, more the harder it's pulled; annoyed enough, or pulled past 90% for over a
//     second, she bites ("She bites"): a bite sound, an angry look, her head jerks back and the finger is pushed out.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace Touch
{
    partial class Body
    {
        static readonly string[] MouthShapeNames = { "SideL", "DownL", "SideR", "DownR", "LowerDown", "UpperUp" };
        const int MSideL = 0, MDownL = 1, MSideR = 2, MDownR = 3, MLowerDown = 4, MUpperUp = 5, MShapes = 6;
        const float MouthBuilt = 1.5f;
        // How far each shape moves at weight 100 / MouthBuilt (m, at her scale 1).
        static readonly float[] MouthMove = { 0.025f, 0.016f, 0.025f, 0.016f, 0.012f, 0.008f };

        Hole mouth;
        SkinnedMeshRenderer mouthFace;
        Mesh mouthMesh; // the face mesh she was measured on
        float nextMouthCheck, mouthHalfL = 0.015f, mouthHalfR = 0.015f; // corners' distance from the middle (m)
        readonly int[] mouthIdx = { -1, -1, -1, -1, -1, -1 };
        int mouthJawIdx = -1;
        readonly float[] mouthNow = new float[MShapes];
        float jawNow, jawBase, jawWritten = -1f;
        bool mouthQuiet = true;
        Vector3 mouthPull, mouthPullS;
        float nextBite;

        /// <summary>How far her left (or right) mouth corner is from the middle (m).</summary>
        public float MouthCorner(bool left) { return left ? mouthHalfL : mouthHalfR; }

        static string MouthShapeName(int i) { return "Touch_mouth_" + MouthShapeNames[i]; }
        static float Gauss(float v, float s) { float q = v / s; return Mathf.Exp(-q * q); }

        /// <summary>Her mouth as an opening (head space), found on her face mesh; null before her head's directions are known.</summary>
        public Hole MouthHole()
        {
            if (head == null || Go == null || headUp.sqrMagnitude < 0.5f) return null;
            if (Time.unscaledTime < nextMouthCheck) return mouth;
            nextMouthCheck = Time.unscaledTime + 2f;
            var ft = Go.transform.Find("Face");
            var r = ft != null ? ft.GetComponent<SkinnedMeshRenderer>() : null;
            var mesh = r != null ? r.sharedMesh : null;
            if (mouth != null && r == mouthFace && mesh == mouthMesh) return mouth;
            try { FindMouth(r); }
            catch (Exception e) { TouchPlugin.Log.LogWarning("Mouth: finding her mouth failed: " + e); mouth = null; nextMouthCheck = Time.unscaledTime + 30f; }
            return mouth;
        }

        void FindMouth(SkinnedMeshRenderer r)
        {
            float k = Scale;
            if (mouthFace != null && mouthJawIdx >= 0 && jawWritten >= 0f && mouthFace.sharedMesh == mouthMesh && mouthJawIdx < mouthMesh.blendShapeCount)
                mouthFace.SetBlendShapeWeight(mouthJawIdx, jawBase); // hand the old face's jaw back
            mouthFace = r; mouthMesh = r != null ? r.sharedMesh : null;
            for (int i = 0; i < MShapes; i++) { mouthIdx[i] = -1; mouthNow[i] = 0f; }
            mouthJawIdx = -1; jawWritten = -1f; jawNow = 0f;
            var mesh = mouthMesh;
            string why = null;
            int a = -1;
            if (mesh == null) why = "no face mesh";
            else if (!mesh.isReadable) why = "her face mesh isn't readable";
            else
            {
                for (int i = 0; i < mesh.blendShapeCount && a < 0; i++) if (mesh.GetBlendShapeName(i).EndsWith("MTH_A", StringComparison.OrdinalIgnoreCase)) a = i;
                if (a < 0) why = "no mouth-open (MTH_A) shape on her face";
            }
            if (why != null) { FallbackMouth(why); return; }

            var watch = Stopwatch.StartNew();
            Vector3 U = headUp, F = headFwd, L = headLeft, O = head.position;
            // Her face as it is with every shape at zero: mouth closed, no expression.
            int n = mesh.vertexCount, bc = mesh.blendShapeCount;
            var weights = new float[bc];
            for (int i = 0; i < bc; i++) { weights[i] = r.GetBlendShapeWeight(i); if (weights[i] != 0f) r.SetBlendShapeWeight(i, 0f); }
            var bake = new Mesh();
            Vector3[] pv; Matrix4x4 toWorld;
            try { r.BakeMesh(bake); pv = bake.vertices; toWorld = Baked.ToWorld(r, bake); }
            finally { UnityEngine.Object.Destroy(bake); for (int i = 0; i < bc; i++) if (weights[i] != 0f) r.SetBlendShapeWeight(i, weights[i]); }
            if (pv.Length != n) { FallbackMouth("her face baked to a different vertex count"); return; }
            var dv = new Vector3[n];
            mesh.GetBlendShapeFrameVertices(a, mesh.GetBlendShapeFrameCount(a) - 1, dv, null, null);

            // Skin (lips, face), the inside of her mouth (teeth, tongue), or neither (eyes, brows, lashes).
            var kind = new byte[n];
            var mats = r.sharedMaterials;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                var mn = sm < mats.Length && mats[sm] != null ? mats[sm].name.ToLowerInvariant() : "";
                byte kk = Has(mn, "eye", "brow", "lash", "iris", "highlight") ? (byte)0 : Has(mn, "mouth", "teeth", "tooth", "tongue") ? (byte)2 : (byte)1;
                if (kk == 0) continue;
                foreach (var ix in mesh.GetIndices(sm)) if (ix >= 0 && ix < n && kind[ix] != 1) kind[ix] = kk;
            }
            var used = Skin.Drawn(mesh);
            if (used != null && used.Length == n) for (int i = 0; i < n; i++) if (!used[i]) kind[i] = 0;

            float maxD = 0f;
            for (int i = 0; i < n; i++) if (kind[i] == 1) maxD = Mathf.Max(maxD, dv[i].magnitude);
            if (maxD < 1e-7f) { FallbackMouth("her mouth-open shape doesn't move her face"); return; }
            var x = new float[n]; var u = new float[n]; var f = new float[n]; var lower = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (kind[i] == 0) continue;
                var p = toWorld.MultiplyPoint3x4(pv[i]) - O;
                x[i] = Vector3.Dot(p, L); u[i] = Vector3.Dot(p, U); f[i] = Vector3.Dot(p, F);
                lower[i] = dv[i].magnitude > 0.15f * maxD;
            }
            // Where her lips meet: the top of what the shape moves most, on her midline.
            float mid = 0.006f * k, uLip = float.MinValue;
            for (int i = 0; i < n; i++)
                if (kind[i] == 1 && Mathf.Abs(x[i]) < mid && dv[i].magnitude > 0.45f * maxD) uLip = Mathf.Max(uLip, u[i]);
            if (uLip == float.MinValue) { FallbackMouth("no lower lip on her midline"); return; }
            // The front of her lips there.
            float fLip = float.MinValue;
            for (int i = 0; i < n; i++)
                if (kind[i] == 1 && Mathf.Abs(x[i]) < mid && Mathf.Abs(u[i] - uLip) < 0.006f * k) fLip = Mathf.Max(fLip, f[i]);
            // Her mouth corners: the outermost skin the shape moves (a little) at that height, not far behind her lips.
            float cl = 0f, cr = 0f;
            for (int i = 0; i < n; i++)
            {
                if (kind[i] != 1 || Mathf.Abs(u[i] - uLip) > 0.005f * k || dv[i].magnitude < 0.1f * maxD || f[i] < fLip - 0.025f * k) continue;
                cl = Mathf.Max(cl, x[i]); cr = Mathf.Max(cr, -x[i]);
            }
            bool cornersOk = cl > 0.005f * k && cl < 0.04f * k && cr > 0.005f * k && cr < 0.04f * k;
            mouthHalfL = cornersOk ? cl : 0.015f * k;
            mouthHalfR = cornersOk ? cr : 0.015f * k;

            var E = O + U * uLip + F * (fLip - 0.002f * k);
            mouth = new Hole { Mouth = true, Ref = head, PointLocal = head.InverseTransformPoint(E), AxisLocal = head.InverseTransformDirection(-F), Max = 0.05f * k, FromMesh = true };
            string shapes;
            try { shapes = BuildMouthShapes(r, mesh, kind, lower, x, u, f, uLip, fLip, k, U, F, L); }
            catch (Exception e) { shapes = "stretch shapes failed: " + e.Message; }
            mouthJawIdx = a;
            TouchPlugin.Log.LogInfo(string.Format("Mouth on {0} from {1} ({2} vertices, open shape {3}): her lips meet {4:F1} cm {5} her head bone and {6:F1} cm in front of it, corners {7:F1} and {8:F1} cm from the middle{9}; {10} ({11} ms).",
                Go.name, r.name, n, mesh.GetBlendShapeName(a), Mathf.Abs(uLip) * 100f, uLip >= 0f ? "above" : "below", fLip * 100f, mouthHalfL * 100f, mouthHalfR * 100f,
                cornersOk ? "" : " (guessed: none found)", shapes, watch.ElapsedMilliseconds));
        }

        static bool Has(string s, params string[] parts) { foreach (var p in parts) if (s.Contains(p)) return true; return false; }

        void FallbackMouth(string why)
        {
            float k = Scale;
            Vector3 c;
            if (leftEye != null && rightEye != null) c = (leftEye.position + rightEye.position) * 0.5f - headUp * (0.042f * k) + headFwd * (0.008f * k);
            else c = head.position + headUp * (0.01f * k) + headFwd * (0.075f * k);
            mouthHalfL = mouthHalfR = 0.015f * k;
            mouth = new Hole { Mouth = true, Ref = head, PointLocal = head.InverseTransformPoint(c), AxisLocal = head.InverseTransformDirection(-headFwd), Max = 0.045f * k, FromMesh = false };
            TouchPlugin.Log.LogInfo("Mouth on " + Go.name + ": " + why + "; placed from her " + (leftEye != null && rightEye != null ? "eyes" : "head bone") + ", and it won't stretch.");
        }

        /// <summary>Add the stretch shapes to her face mesh (unless it has them). Returns what was done, for the log.</summary>
        string BuildMouthShapes(SkinnedMeshRenderer r, Mesh mesh, byte[] kind, bool[] lower, float[] x, float[] u, float[] f, float uLip, float fLip, float k, Vector3 U, Vector3 F, Vector3 L)
        {
            int have = 0;
            for (int i = 0; i < MShapes; i++) { mouthIdx[i] = mesh.GetBlendShapeIndex(MouthShapeName(i)); if (mouthIdx[i] >= 0) have++; }
            if (have > 0) return "its stretch shapes were there already";
            int n = mesh.vertexCount;
            var bones = r.bones; var bp = mesh.bindposes; var bw = mesh.boneWeights;
            if (bw == null || bw.Length != n || bp == null || bp.Length == 0) return "no bone weights, so no stretch shapes";
            var boneM = new Matrix4x4[bp.Length];
            var boneOk = new bool[bp.Length];
            for (int j = 0; j < bp.Length; j++)
                if (j < bones.Length && bones[j] != null) { boneM[j] = bones[j].localToWorldMatrix * bp[j]; boneOk[j] = true; }

            var deltas = new Vector3[MShapes][];
            int count = 0;
            var world = new Vector3[MShapes];
            for (int i = 0; i < n; i++)
            {
                if (kind[i] == 0) continue;
                float uu = u[i] - uLip, ff = f[i] - fLip, xx = x[i];
                float front = Smooth01((ff + 0.03f * k) / (0.012f * k)); // fades out deep inside her head
                if (front <= 0f) continue;
                bool skin = kind[i] == 1, low = lower[i];
                float inside = skin ? 1f : 0.5f;
                float vert = Gauss(uu, 0.014f * k), vertD = Gauss(uu, 0.02f * k);
                Array.Clear(world, 0, MShapes);
                bool any = false;
                for (int side = 0; side < 2; side++)
                {
                    float sg = side == 0 ? 1f : -1f, c = side == 0 ? mouthHalfL : mouthHalfR;
                    float xs = sg * xx;
                    // From nothing in the middle up to all at the corner, then fading out over her cheek.
                    float lat = xs <= 0f ? 0f : xs < c ? Smooth01(xs / c) : Gauss(xs - c, 0.022f * k);
                    if (lat < 1e-3f) continue;
                    float w = lat * front * inside;
                    var outDir = (L * sg - F * 0.25f).normalized; // out to the side, round her face
                    var s = outDir * (MouthMove[MSideL] * k * vert * w);
                    if (skin) s += (low ? -U : U) * (0.004f * k * lat * front * Gauss(uu, 0.006f * k)); // her lips part at the corner
                    world[side == 0 ? MSideL : MSideR] = s;
                    world[side == 0 ? MDownL : MDownR] = -U * (MouthMove[MDownL] * k * vertD * w);
                    any = true;
                }
                float midW = Gauss(xx, 0.016f * k) * front;
                if (low && uu < 0.003f * k) { world[MLowerDown] = -U * (MouthMove[MLowerDown] * k * midW * (skin ? 1f : 0.25f) * Gauss(Mathf.Min(uu, 0f), 0.012f * k)); any = true; }
                if (!low && skin && uu > -0.002f * k) { world[MUpperUp] = U * (MouthMove[MUpperUp] * k * midW * Gauss(uu, 0.01f * k)); any = true; }
                if (!any) continue;

                float had;
                var M = SkinMatrix(bw[i], boneM, boneOk, out had);
                if (had < 0.5f) continue;
                var inv = M.inverse;
                bool moved = false;
                for (int si = 0; si < MShapes; si++)
                {
                    if (world[si].sqrMagnitude < 1e-12f) continue;
                    if (deltas[si] == null) deltas[si] = new Vector3[n];
                    deltas[si][i] = inv.MultiplyVector(world[si] * MouthBuilt);
                    moved = true;
                }
                if (moved) count++;
            }
            if (count == 0) return "no vertices around her mouth, so no stretch shapes";
            int before = mesh.blendShapeCount;
            var keep = new float[before];
            for (int i = 0; i < before; i++) keep[i] = r.GetBlendShapeWeight(i);
            for (int si = 0; si < MShapes; si++) if (deltas[si] != null) mesh.AddBlendShapeFrame(MouthShapeName(si), 100f, deltas[si], null, null);
            r.sharedMesh = null;
            r.sharedMesh = mesh;
            for (int i = 0; i < before; i++) if (keep[i] != 0f) r.SetBlendShapeWeight(i, keep[i]);
            for (int si = 0; si < MShapes; si++) mouthIdx[si] = mesh.GetBlendShapeIndex(MouthShapeName(si));
            return string.Format("stretch shapes added ({0} vertices, {1} shapes before)", count, before);
        }

        /// <summary>The Mouth zone: a small sphere just in front of her lips. From PlacePart.</summary>
        void PlaceMouth(Zone z, float s)
        {
            var m = MouthHole();
            if (m == null) { z.Valid = false; return; }
            var A = HoleAxis(m);
            z.A = z.B = HoleEntry(m) - A * (0.02f * s);
            z.R = 0.10f * s;
            z.Out = -A;
        }

        /// <summary>How far toward a mouth corner the finger is, 0 (middle) .. 1 (at a corner).</summary>
        float CornerAmount(float hookX)
        {
            float c = hookX >= 0f ? mouthHalfL : mouthHalfR;
            return Smooth01((Mathf.Abs(hookX) / Mathf.Max(1e-4f, c) - 0.35f) / 0.5f);
        }

        // --- The finger in her mouth ---------------------------------------------------------------------------------

        /// <summary>A finger in her mouth, each frame (from GrabLogic.UpdateFinger): along her lips, hooked or not, the
        /// pull on what it hooks. False = it slipped out.</summary>
        public bool MouthFinger(Hand h, Grab g, Settings s, float dt)
        {
            var m = g.Hole;
            float k = Scale;
            var E = HoleEntry(m); var A = HoleAxis(m);
            var tip = h.PointTip(0);
            var off = tip - E;
            float along = Vector3.Dot(off, A), x = Vector3.Dot(off, headLeft), up = Vector3.Dot(off, headUp);
            bool hookNow = g.Hook > 0.55f && g.Depth > 0.006f * k && s.MouthStretch.Value > 0.01f && mouthIdx.Any(i => i >= 0);
            if (!g.Hooked && hookNow)
            {
                g.Hooked = true;
                g.HookRefLocal = head.InverseTransformPoint(tip);
                TouchPlugin.Log.LogInfo(string.Format("Mouth: finger hooked {0} on {1}.", CornerAmount(g.HookX) > 0.5f ? (g.HookX >= 0f ? "in her left mouth corner" : "in her right mouth corner") : "behind her lips, in the middle", Go.name));
            }
            else if (g.Hooked && g.Hook < 0.35f) { g.Hooked = false; g.MouthPull = g.MouthRaw = Vector3.zero; g.Stretch = 0f; g.OverSince = -1f; }

            if (!g.Hooked)
            {
                if (along < -0.035f * k || Mathf.Abs(up) > 0.035f * k || x > mouthHalfL + 0.03f * k || -x > mouthHalfR + 0.03f * k) return false;
                g.HookX = Mathf.MoveTowards(g.HookX, Mathf.Clamp(x, -mouthHalfR, mouthHalfL), 0.12f * k * dt);
                g.Stretch = 0f; g.MouthPull = g.MouthRaw = Vector3.zero;
                return true;
            }
            var raw = tip - head.TransformPoint(g.HookRefLocal);
            float S = MouthMove[MSideL] * k * Mathf.Clamp(s.MouthStretch.Value, 0.05f, MouthBuilt);
            float mag = raw.magnitude;
            if (mag > 3f * S + 0.02f * k)
            {
                TouchPlugin.Log.LogInfo(string.Format("Mouth: pulled {0:F1} cm, the finger slipped off her lip.", mag * 100f));
                return false;
            }
            float follow = S * (1f - Mathf.Exp(-mag / S));
            g.MouthRaw = raw;
            g.MouthPull = mag > 1e-6f ? raw / mag * follow : Vector3.zero;
            g.Stretch = follow / S;
            g.PeakStretchM = Mathf.Max(g.PeakStretchM, follow);
            if (g.Stretch > 0.9f) { if (g.OverSince < 0f) g.OverSince = Time.unscaledTime; }
            else g.OverSince = -1f;
            return true;
        }

        /// <summary>Where the drawn finger goes in her mouth (along her lips, and with what it hooks) and which way the palm faces.</summary>
        public void MouthHand(Grab g, ref Vector3 tipAt, out Vector3 palmTo)
        {
            // Curled, the fingertip sits just behind her lips (where it hooks), not as deep as the straight finger went.
            tipAt = HoleEntry(g.Hole) + HoleAxis(g.Hole) * Mathf.Lerp(g.Depth, Mathf.Min(g.Depth, 0.012f * Scale), Mathf.Clamp01(g.Hook));
            tipAt += headLeft * g.HookX;
            if (g.Hooked) tipAt += g.MouthPull;
            float c = CornerAmount(g.HookX);
            var side = g.HookX >= 0f ? headLeft : -headLeft;
            bool upperLip = g.Hooked && Vector3.Dot(g.MouthPull, headUp) > 0.3f * g.MouthPull.magnitude && g.MouthPull.sqrMagnitude > 1e-8f;
            // The finger's pad (the palm side) toward what it hooks: the corner, or her lower (upper) lip in the middle.
            palmTo = Vector3.Slerp(upperLip ? headUp : -headUp, side, c);
        }

        /// <summary>Her feelings with a finger in her mouth. From FeelFinger.</summary>
        void FeelMouth(Grab g, Hand h, Settings s, ref float he, ref float ha)
        {
            float now = Time.unscaledTime;
            float kinky = Personality("Kinky");
            float depth = g.Hole.Max > 0f ? Mathf.Clamp01(g.Depth / g.Hole.Max) : 0f;
            float speed = Mathf.Abs(g.DepthSpeed) / Mathf.Max(0.3f, Scale);
            bool rough = speed > 0.15f;
            he = (0.03f + 0.07f * kinky) * (1f + 0.6f * g.Hook) * (1f - 0.6f * g.Stretch);
            ha = 0.02f + (0.05f + 0.25f * g.Stretch) * (1f - 0.6f * kinky) + (rough ? 0.25f : 0f) + (depth > 0.8f ? 0.08f : 0f);
            if (g.Depth > 0.004f && !g.Inside)
            {
                g.Inside = true;
                Voice(s, new[] { "ASMRGasp", "Hmmmmm" }, 1f, true);
                Look(kinky > 0.5f ? "Fun" : "Surprised", 1.0f, s);
            }
            else if (g.Depth < 0.002f) g.Inside = false;
            if (g.Inside) Voice(s, g.Hooked && g.Stretch > 0.5f ? new[] { "Uhhh", "MuffledMoan" } : new[] { "MuffledMoan", "Hmmmmm", "ASMRMmmm" }, g.Hooked ? 0.5f : 0.25f);
            if (g.Hooked) mouthPull += Vector3.ClampMagnitude(g.MouthRaw, 0.08f * Scale);
            if (s.MouthBite.Value && now >= nextBite && g.Depth > 0.004f
                && (Annoy > 0.7f || (g.OverSince > 0f && now - g.OverSince > 1.2f && kinky < 0.8f)))
                Bite(h, g, s);
        }

        void Bite(Hand h, Grab g, Settings s)
        {
            float now = Time.unscaledTime;
            nextBite = now + 5f;
            TouchPlugin.Log.LogInfo(string.Format("Mouth: she bit the {0} hand's finger (annoy {1:F2}, stretch {2:F2}) and pushed it out.", h.IsTest ? "test" : h.Left ? "left" : "right", Annoy, g.Stretch));
            Voice(s, new[] { "BaseBite" }, 1f, true);
            Look("Angry", 1.4f, s);
            GrabLogic.Release(h, g, s, true);
            h.Buzz(0.9f * s.Haptics.Value, 0.12f);
            noGrabUntil = now + 2f;
            Annoy = Mathf.Clamp01(Annoy + 0.1f);
            headSpeed += headLeft * 6f * Mathf.Max(0.3f, s.Flinch.Value) * (2f * Mathf.PI * 2.6f); // her head jerks back
        }

        /// <summary>Her head follows a hooked pull a little (up to 12°). From ApplyParts.</summary>
        void ApplyMouthPull(float dt)
        {
            float kk = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / 0.15f);
            mouthPullS = Vector3.Lerp(mouthPullS, mouthPull, kk);
            mouthPull = Vector3.zero;
            if (mouthPullS.sqrMagnitude < 1e-8f || head == null || mouth == null) return;
            var pivot = neck != null ? neck.position : head.position;
            var r = HoleEntry(mouth) - pivot;
            if (r.sqrMagnitude < 1e-6f) return;
            // Turned so her mouth moves half the pull's way.
            var rot = Vector3.ClampMagnitude(Vector3.Cross(r.normalized, mouthPullS) / r.magnitude * Mathf.Rad2Deg * 0.5f, 12f);
            Rotate(neck, rot * 0.4f);
            Rotate(head, rot * 0.6f);
        }

        // --- Her mouth's shapes, each frame ------------------------------------------------------------------------

        /// <summary>Her mouth this frame, from the hands. From TouchPlugin.LateStep, after the hands are placed.</summary>
        public void MouthStep(Hand[] hands, Settings s, float dt)
        {
            var m = mouth;
            var r = mouthFace;
            bool ok = m != null && r != null && r.sharedMesh != null && r.sharedMesh == mouthMesh && head != null && Go != null;
            float jaw = 0f;
            var t = new float[MShapes];
            bool active = false;
            if (ok)
            {
                float k = Scale;
                var E = HoleEntry(m); var A = HoleAxis(m);
                foreach (var h in hands)
                {
                    if (h == null || !h.Active) continue;
                    var g = h.Held;
                    if (g != null && g.Finger && g.B == this && g.Hole == m)
                    {
                        active = true;
                        float depth = Mathf.Clamp01(g.Depth / Mathf.Max(0.005f, m.Max));
                        float c = CornerAmount(g.HookX);
                        jaw = Mathf.Max(jaw, 0.2f + 0.2f * depth);
                        int si = g.HookX >= 0f ? MSideL : MSideR, di = si + 1;
                        t[si] = Mathf.Max(t[si], c * 0.004f / MouthMove[si]); // the finger itself in the corner
                        if (g.Hooked)
                        {
                            var P = g.MouthPull / k;
                            float px = Vector3.Dot(P, headLeft) * (g.HookX >= 0f ? 1f : -1f), pu = Vector3.Dot(P, headUp), pf = Vector3.Dot(P, headFwd);
                            float outw = Mathf.Max(0f, px + 0.5f * Mathf.Max(0f, pf)), down = Mathf.Max(0f, -pu), up = Mathf.Max(0f, pu);
                            t[si] = Mathf.Max(t[si], c * outw / MouthMove[si]);
                            t[di] = Mathf.Max(t[di], c * down / MouthMove[di]);
                            t[MLowerDown] = Mathf.Max(t[MLowerDown], (1f - c) * (down + 0.5f * Mathf.Max(0f, pf)) / MouthMove[MLowerDown]);
                            t[MUpperUp] = Mathf.Max(t[MUpperUp], (1f - c) * up / MouthMove[MUpperUp]);
                            jaw = Mathf.Max(jaw, 0.3f + 0.3f * Mathf.Clamp01((down + Mathf.Max(0f, pf)) / MouthMove[MDownL]));
                        }
                        continue;
                    }
                    if (g != null) continue;
                    // A fingertip at her lips: she parts them a little.
                    var off = h.PointTip(0) - E;
                    float along = Vector3.Dot(off, A), lat = (off - A * along).magnitude;
                    if (lat < 0.02f * k && along > -0.02f * k && along < 0.005f * k) { jaw = Mathf.Max(jaw, 0.12f * (1f - lat / (0.02f * k))); active = true; }
                }
            }
            if (!active && mouthQuiet) return;
            float amount = s.MouthStretch.Value > 0.01f ? 1f : 0f;
            bool still = jaw <= 0f;
            for (int i = 0; i < MShapes; i++)
            {
                float target = Mathf.Clamp(t[i] * amount, 0f, MouthBuilt);
                float cur = mouthNow[i];
                cur += (target - cur) * (1f - Mathf.Exp(-Mathf.Max(0f, dt) / (target > cur ? 0.05f : 0.2f)));
                mouthNow[i] = cur < 1e-4f && target <= 0f ? 0f : cur;
                if (mouthNow[i] > 0f) still = false;
            }
            jawNow += (jaw - jawNow) * (1f - Mathf.Exp(-Mathf.Max(0f, dt) / (jaw > jawNow ? 0.12f : 0.25f)));
            if (jawNow < 1e-3f && jaw <= 0f) jawNow = 0f; else still = false;
            if (!ok) { mouthQuiet = true; return; }
            for (int i = 0; i < MShapes; i++)
            {
                int idx = mouthIdx[i];
                if (idx < 0 || idx >= r.sharedMesh.blendShapeCount) continue;
                float w = Mathf.Clamp(mouthNow[i] / MouthBuilt * 100f, 0f, 100f);
                if (Mathf.Abs(r.GetBlendShapeWeight(idx) - w) > 0.05f) r.SetBlendShapeWeight(idx, w);
            }
            if (mouthJawIdx >= 0 && mouthJawIdx < r.sharedMesh.blendShapeCount)
            {
                float cur = r.GetBlendShapeWeight(mouthJawIdx);
                if (jawWritten < 0f || Mathf.Abs(cur - jawWritten) > 0.5f) jawBase = cur; // the game set it since: that's its own value
                if (jawNow > 0.005f) { float w = Mathf.Max(jawBase, jawNow * 100f); r.SetBlendShapeWeight(mouthJawIdx, w); jawWritten = w; }
                else if (jawWritten >= 0f) { r.SetBlendShapeWeight(mouthJawIdx, jawBase); jawWritten = -1f; }
            }
            mouthQuiet = still;
        }

        /// <summary>Her mouth now (for the log and the close-up pictures).</summary>
        public string MouthState()
        {
            return string.Format("open {0:F2}, corner out L {1:F2} R {2:F2}, corner down L {3:F2} R {4:F2}, lower lip down {5:F2}, upper lip up {6:F2} (shapes {7})",
                jawNow, mouthNow[MSideL], mouthNow[MSideR], mouthNow[MDownL], mouthNow[MDownR], mouthNow[MLowerDown], mouthNow[MUpperUp],
                mouthIdx.Count(i => i >= 0) == MShapes ? "on her face" : mouthIdx.Count(i => i >= 0) + " of " + MShapes);
        }

        void EndMouth()
        {
            if (mouthFace != null && mouthJawIdx >= 0 && jawWritten >= 0f && mouthFace.sharedMesh == mouthMesh && mouthJawIdx < mouthMesh.blendShapeCount)
                mouthFace.SetBlendShapeWeight(mouthJawIdx, jawBase);
            jawWritten = -1f;
        }
    }
}
