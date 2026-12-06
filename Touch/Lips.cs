// Lips — her openings part around a finger instead of the finger phasing into her (Phase 3+).
//
//   * Blend shapes are added to her body mesh (in place, on the mesh the renderer uses now), once per mesh, around
//     each opening found on her mesh (Body.Holes, FromMesh only): Touch_<pussy|anus>_<Spread|Hug|DragIn|DragOut|Dent>.
//     They're built in her pose at that moment: each vertex's move is worked out in world space (around the
//     opening's axis) and turned back into mesh space through that vertex's skin matrix, so the shapes follow her
//     bones in any pose. Built at 1.5x their normal size (weight 100 = 1.5, so "Lips spread" can go to 1.5).
//     A mesh another mod swaps in is checked again: one that already has the shapes
//     (a copy of ours) is used as it is, one without gets them.
//   * Spread: the lips part sideways (pussy) or the rim opens all round (anus), the middle sinks in, the lips lift
//     a little. Hug: the rim closes on the finger and is drawn in with it. DragIn / DragOut: the rim follows the
//     finger's movement. Dent: a fingertip pressing at the opening before it goes in.
//   * Driven every frame (after the hands are placed) from the fingers in her: depth, speed;
//     and from a free fingertip at the opening (dent, a slight part). Easing: quick to open, slower to close.
//   * Opening tint: a small dark funnel at the opening, as wide as the spread, so what shows between the parted lips
//     is dark instead of stretched skin. Unlit (Sprites/Default), alpha fading to its rim, hidden while closed.
//   * Works with Model Shaders off: these are plain mesh blend shapes.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace Touch
{
    partial class Body
    {
        static readonly string[] LipShapeNames = { "Spread", "Hug", "DragIn", "DragOut", "Dent" };
        const int LSpread = 0, LHug = 1, LDragIn = 2, LDragOut = 3, LDent = 4, LShapes = 5;
        const float LipBuilt = 1.5f;

        class LipMesh
        {
            public SkinnedMeshRenderer R;
            public Mesh Mesh;
            public readonly int[,] Index = new int[2, LShapes]; // [0 anus / 1 pussy, shape], -1 = none
        }

        class Opening
        {
            public GameObject Go;
            public MeshRenderer R;
            public Material Mat;
        }

        readonly List<LipMesh> lipMeshes = new List<LipMesh>();
        readonly HashSet<int> lipNoRegion = new HashSet<int>(); // meshes without vertices at her openings
        readonly float[,] lipNow = new float[2, LShapes];
        readonly Opening[] openings = new Opening[2];
        int lipKey, lipLayer = -1;
        float nextLipCheck;
        bool lipsQuiet, lipNoMeshLogged;

        static string LipShapeName(int hole, int shape) { return "Touch_" + (hole == 0 ? "anus" : "pussy") + "_" + LipShapeNames[shape]; }

        /// <summary>Her lips this frame, from the hands. From TouchPlugin.LateStep, after the hands are placed.</summary>
        public void LipsStep(Hand[] hands, Settings s, float dt)
        {
            float amount = Mathf.Clamp(s.LipsSpread.Value, 0f, LipBuilt);
            var hs = Holes();
            if (amount <= 0f || hs == null || hips == null || Go == null)
            {
                if (!lipsQuiet) { Array.Clear(lipNow, 0, lipNow.Length); ApplyLips(0f); HideOpenings(); lipsQuiet = true; }
                return;
            }
            lipsQuiet = false;
            try { EnsureLipShapes(hs); }
            catch (Exception e) { TouchPlugin.Log.LogWarning("Lips: building the shapes failed: " + e); nextLipCheck = Time.unscaledTime + 30f; }

            float k = Scale;
            bool clothed = Clothed();
            for (int hi = 0; hi < 2; hi++)
            {
                var hole = hs.FirstOrDefault(x => x.Anal == (hi == 0));
                float spread = 0f, hug = 0f, drag = 0f, dent = 0f;
                if (hole != null && !clothed) // clothed below: her clothes don't open (a finger in the anus goes through them)
                {
                    var E = HoleEntry(hole); var A = HoleAxis(hole);
                    foreach (var h in hands)
                    {
                        if (h == null || !h.Active) continue;
                        var g = h.Held;
                        if (g != null && g.Finger && g.B == this && g.Hole == hole)
                        {
                            float d = g.Depth;
                            float open = Smooth01(d / (0.012f * k)); // one finger in the anus, two in her pussy: both open fully
                            spread = Mathf.Max(spread, Mathf.Max(open, 0.12f));
                            hug = Mathf.Max(hug, 0.8f * Smooth01(d / (0.02f * k)));
                            float dr = Mathf.Clamp(g.DepthSpeed / (0.08f * k), -1f, 1f) * Smooth01(d / (0.01f * k));
                            if (Mathf.Abs(dr) > Mathf.Abs(drag)) drag = dr;
                            continue;
                        }
                        if (g != null) continue;
                        // A free fingertip pressing at the opening.
                        var off = h.PointTip(hole.Anal ? 0 : 1) - E;
                        float along = Vector3.Dot(off, A), lat = (off - A * along).magnitude;
                        if (lat < 0.02f * k && along > -0.015f * k && along < 0.006f * k)
                            dent = Mathf.Max(dent, Smooth01((along + 0.015f * k) / (0.015f * k)) * (1f - lat / (0.02f * k)));
                    }
                    spread = Mathf.Max(spread, 0.12f * dent);
                }
                Ease(hi, LSpread, spread, 0.08f, 0.25f, dt);
                Ease(hi, LHug, hug, 0.08f, 0.25f, dt);
                Ease(hi, LDragIn, Mathf.Max(0f, drag), 0.05f, 0.15f, dt);
                Ease(hi, LDragOut, Mathf.Max(0f, -drag), 0.05f, 0.15f, dt);
                Ease(hi, LDent, dent, 0.06f, 0.2f, dt);
            }
            ApplyLips(amount);
            PlaceOpenings(hs, amount, s.OpeningTint.Value);
        }

        void Ease(int hi, int si, float target, float rise, float fall, float dt)
        {
            float cur = lipNow[hi, si];
            float tau = target > cur ? rise : fall;
            cur += (target - cur) * (1f - Mathf.Exp(-Mathf.Max(0f, dt) / tau));
            lipNow[hi, si] = cur < 1e-4f && target <= 0f ? 0f : cur;
        }

        /// <summary>How open her lips are now (for the log and the close-up pictures).</summary>
        public string LipState(Hole h)
        {
            int hi = h.Anal ? 0 : 1;
            return string.Format("spread {0:F2}, hug {1:F2}, drag in {2:F2}, drag out {3:F2}, dent {4:F2} ({5} mesh{6} with the shapes)",
                lipNow[hi, LSpread], lipNow[hi, LHug], lipNow[hi, LDragIn], lipNow[hi, LDragOut], lipNow[hi, LDent],
                lipMeshes.Count, lipMeshes.Count == 1 ? "" : "es");
        }

        void ApplyLips(float amount)
        {
            for (int i = lipMeshes.Count - 1; i >= 0; i--)
            {
                var lm = lipMeshes[i];
                if (lm.R == null || lm.R.sharedMesh != lm.Mesh) { lipMeshes.RemoveAt(i); nextLipCheck = 0f; continue; }
                for (int hi = 0; hi < 2; hi++)
                    for (int si = 0; si < LShapes; si++)
                    {
                        int idx = lm.Index[hi, si];
                        if (idx < 0) continue;
                        float w = Mathf.Clamp(lipNow[hi, si] * amount / LipBuilt * 100f, 0f, 100f);
                        if (Mathf.Abs(lm.R.GetBlendShapeWeight(idx) - w) > 0.05f) lm.R.SetBlendShapeWeight(idx, w);
                    }
            }
        }

        // --- Building the shapes ----------------------------------------------------------------------------------

        void EnsureLipShapes(Hole[] hs)
        {
            if (Time.unscaledTime < nextLipCheck) return;
            nextLipCheck = Time.unscaledTime + 1f;
            var rs = Skin.Renderers(Go);
            var pick = rs.Where(IsBodyMesh).ToList();
            if (pick.Count == 0)
            {
                if (!lipNoMeshLogged) { lipNoMeshLogged = true; TouchPlugin.Log.LogInfo("Lips: " + Go.name + " has no mesh named Body; her lips won't part."); }
                return;
            }
            int key = pick.Count;
            foreach (var r in pick) key = key * 31 + r.sharedMesh.GetInstanceID();
            lipLayer = TouchPlugin.HandLayer(this);
            if (key == lipKey) return;
            if (!hs.Any(h => h.FromMesh)) return; // fixed spots from her bones: not exact enough to shape her by
            if (key != holesKey) return;          // her openings aren't fitted to these meshes yet (Holes re-checks every 2 s)

            lipMeshes.RemoveAll(lm => lm.R == null || lm.R.sharedMesh != lm.Mesh);
            foreach (var r in pick)
            {
                var mesh = r.sharedMesh;
                if (lipMeshes.Any(lm => lm.R == r)) continue;
                if (lipNoRegion.Contains(mesh.GetInstanceID())) continue;
                if (mesh.GetBlendShapeIndex(LipShapeName(1, LSpread)) < 0 && mesh.GetBlendShapeIndex(LipShapeName(0, LSpread)) < 0)
                {
                    if (!mesh.isReadable) { TouchPlugin.Log.LogInfo("Lips: " + r.name + "'s mesh isn't readable; her lips won't part on it."); lipNoRegion.Add(mesh.GetInstanceID()); continue; }
                    if (!BuildLipShapes(r, hs)) { lipNoRegion.Add(mesh.GetInstanceID()); continue; }
                }
                var made = new LipMesh { R = r, Mesh = mesh };
                int found = 0;
                for (int hi = 0; hi < 2; hi++)
                    for (int si = 0; si < LShapes; si++)
                    {
                        int idx = mesh.GetBlendShapeIndex(LipShapeName(hi, si));
                        made.Index[hi, si] = idx;
                        if (idx >= 0) found++;
                    }
                if (found > 0) lipMeshes.Add(made);
            }
            lipKey = key;
        }

        /// <summary>Add the lip shapes to r's mesh, around her openings as she's posed now. False if no vertex is near one.</summary>
        bool BuildLipShapes(SkinnedMeshRenderer r, Hole[] hs)
        {
            var watch = Stopwatch.StartNew();
            var mesh = r.sharedMesh;
            int n = mesh.vertexCount;
            var bake = new Mesh();
            Vector3[] pv, pn;
            Matrix4x4 toWorld;
            try
            {
                r.BakeMesh(bake);
                pv = bake.vertices; pn = bake.normals;
                toWorld = Baked.ToWorld(r, bake);
            }
            finally { UnityEngine.Object.Destroy(bake); }
            if (pv.Length != n || pn == null || pn.Length != n) { TouchPlugin.Log.LogInfo("Lips: " + r.name + " baked to a different vertex count; skipped."); return false; }

            var bones = r.bones; var bp = mesh.bindposes; var bw = mesh.boneWeights;
            if (bw == null || bw.Length != n || bp == null || bp.Length == 0) { TouchPlugin.Log.LogInfo("Lips: " + r.name + " has no bone weights; skipped."); return false; }
            var boneM = new Matrix4x4[bp.Length];
            var boneOk = new bool[bp.Length];
            for (int j = 0; j < bp.Length; j++)
                if (j < bones.Length && bones[j] != null) { boneM[j] = bones[j].localToWorldMatrix * bp[j]; boneOk[j] = true; }

            var used = Skin.Drawn(mesh);
            if (used != null && used.Length != n) used = null;
            float k = Scale;
            var deltas = new Vector3[2, LShapes][];
            var counts = new int[2];
            var maxMove = new float[2];
            for (int hi = 0; hi < 2; hi++)
            {
                var hole = hs.FirstOrDefault(x => x.Anal == (hi == 0));
                if (hole == null || !hole.FromMesh) continue;
                bool anal = hole.Anal;
                var E = HoleEntry(hole); var A = HoleAxis(hole);
                var L = Vector3.ProjectOnPlane(left, A).normalized;
                var F = Vector3.Cross(A, L).normalized;
                float ax = (anal ? 0.018f : 0.022f) * k, ay = (anal ? 0.018f : 0.028f) * k;
                float inMin = -0.012f * k, inMax = 0.02f * k;
                float soft = 0.003f * k;
                for (int si = 0; si < LShapes; si++) deltas[hi, si] = null;

                for (int i = 0; i < n; i++)
                {
                    if (used != null && !used[i]) continue; // hidden part (her suit's skin while the game body shows)
                    var p = toWorld.MultiplyPoint3x4(pv[i]);
                    var d = p - E;
                    float along = Vector3.Dot(d, A);
                    if (along < inMin || along > inMax) continue;
                    float x = Vector3.Dot(d, L), y = Vector3.Dot(d, F);
                    float re = Mathf.Sqrt((x / ax) * (x / ax) + (y / ay) * (y / ay));
                    if (re >= 1f) continue;
                    var nw = toWorld.MultiplyVector(pn[i]).normalized;
                    if (Vector3.Dot(nw, -A) < -0.5f) continue; // facing deeper into her: not the outside surface
                    float f = Smooth01((1f - re) / 0.7f) * Smooth01((along - inMin) / (0.006f * k)) * Smooth01((inMax - along) / (0.008f * k));
                    if (f < 1e-3f) continue;

                    // Skin matrix of this vertex as posed now: world = M * mesh.
                    float had;
                    var M = SkinMatrix(bw[i], boneM, boneOk, out had);
                    if (had < 0.5f) continue; // most of its weight on missing bones
                    var inv = M.inverse;

                    float rr = Mathf.Sqrt(x * x + y * y);
                    float center = Mathf.Exp(-(rr / (0.007f * k)) * (rr / (0.007f * k)));
                    // Which way "out from the middle" is: sideways for the slit, all round for the anus.
                    Vector3 side; float sideAmt;
                    if (anal) { side = rr > 1e-6f ? (x * L + y * F) / rr : Vector3.zero; sideAmt = rr / Mathf.Sqrt(rr * rr + soft * soft); }
                    else { side = x >= 0f ? L : -L; sideAmt = Mathf.Abs(x) / Mathf.Sqrt(x * x + soft * soft); }

                    var spread = side * ((anal ? 0.008f : 0.011f) * k * sideAmt * f)
                        + A * ((anal ? 0.005f : 0.006f) * k * center * f)
                        - A * (0.002f * k * sideAmt * (1f - center) * f);
                    float rim = f * Mathf.Exp(-(rr / (0.008f * k)) * (rr / (0.008f * k)));
                    var hug = A * (0.004f * k * rim) - side * (0.003f * k * sideAmt * rim);
                    float near = f * Mathf.Exp(-(rr / (0.012f * k)) * (rr / (0.012f * k)));
                    var dragIn = A * (0.005f * k * near);
                    var dent = A * (0.004f * k * f * Mathf.Exp(-(rr / (0.009f * k)) * (rr / (0.009f * k))));

                    var world = new[] { spread, hug, dragIn, -dragIn, dent };
                    for (int si = 0; si < LShapes; si++)
                    {
                        if (deltas[hi, si] == null) deltas[hi, si] = new Vector3[n];
                        deltas[hi, si][i] = inv.MultiplyVector(world[si] * LipBuilt);
                    }
                    counts[hi]++;
                    maxMove[hi] = Mathf.Max(maxMove[hi], spread.magnitude);
                }
            }
            if (counts[0] == 0 && counts[1] == 0)
            {
                TouchPlugin.Log.LogInfo(string.Format("Lips: {0} ({1} vertices) has no vertices at her openings; no shapes added.", r.name, n));
                return false;
            }

            // Keep the weights she has now: the renderer is given its mesh again so it picks up the new shapes.
            int before = mesh.blendShapeCount;
            var weights = new float[before];
            for (int i = 0; i < before; i++) weights[i] = r.GetBlendShapeWeight(i);
            for (int hi = 0; hi < 2; hi++)
                for (int si = 0; si < LShapes; si++)
                    if (deltas[hi, si] != null) mesh.AddBlendShapeFrame(LipShapeName(hi, si), 100f, deltas[hi, si], null, null);
            r.sharedMesh = null;
            r.sharedMesh = mesh;
            for (int i = 0; i < before; i++) if (weights[i] != 0f) r.SetBlendShapeWeight(i, weights[i]);

            TouchPlugin.Log.LogInfo(string.Format("Lips: shapes added to {0} on {1} ({2} vertices, {3} shapes before): pussy {4} vertices (spread up to {5:F1} cm), anus {6} vertices (up to {7:F1} cm), in {8} ms.",
                r.name, Go.name, n, before, counts[1], maxMove[1] * 100f, counts[0], maxMove[0] * 100f, watch.ElapsedMilliseconds));
            return true;
        }

        /// <summary>Σ weight × bone matrix × bind pose for one vertex (renormalised over the bones that exist);
        /// had = how much of its weight was on a bone that exists.</summary>
        static Matrix4x4 SkinMatrix(BoneWeight w, Matrix4x4[] boneM, bool[] ok, out float had)
        {
            var m = new Matrix4x4();
            had = 0f;
            AddWeighted(ref m, ref had, w.boneIndex0, w.weight0, boneM, ok);
            AddWeighted(ref m, ref had, w.boneIndex1, w.weight1, boneM, ok);
            AddWeighted(ref m, ref had, w.boneIndex2, w.weight2, boneM, ok);
            AddWeighted(ref m, ref had, w.boneIndex3, w.weight3, boneM, ok);
            if (had > 1e-4f && Mathf.Abs(had - 1f) > 1e-4f)
                for (int i = 0; i < 16; i++) m[i] /= had;
            return m;
        }

        static void AddWeighted(ref Matrix4x4 m, ref float had, int j, float w, Matrix4x4[] boneM, bool[] ok)
        {
            if (w <= 0f || j < 0 || j >= boneM.Length || !ok[j]) return;
            had += w;
            var b = boneM[j];
            for (int i = 0; i < 16; i++) m[i] += b[i] * w;
        }

        // --- The dark opening ---------------------------------------------------------------------------------------

        static Mesh funnelMesh;
        static Shader funnelShader;

        /// <summary>A unit funnel: rim at z = 0 (radius 1, clear), a dark ring halfway, the dark middle at z = 1.</summary>
        static Mesh FunnelMesh()
        {
            if (funnelMesh != null) return funnelMesh;
            const int seg = 24;
            var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            var dark = new Color(0.06f, 0.015f, 0.025f, 1f);
            v.Add(new Vector3(0f, 0f, 1f)); c.Add(dark);
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                v.Add(new Vector3(Mathf.Cos(a) * 0.55f, Mathf.Sin(a) * 0.55f, 0.55f)); c.Add(new Color(dark.r, dark.g, dark.b, 0.85f));
            }
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                v.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f)); c.Add(new Color(dark.r, dark.g, dark.b, 0f));
            }
            for (int i = 0; i < seg; i++)
            {
                int a0 = 1 + i, a1 = 1 + (i + 1) % seg, b0 = 1 + seg + i, b1 = 1 + seg + (i + 1) % seg;
                t.Add(0); t.Add(a1); t.Add(a0);
                t.Add(a0); t.Add(a1); t.Add(b1);
                t.Add(a0); t.Add(b1); t.Add(b0);
            }
            funnelMesh = new Mesh { name = "TouchOpening" };
            funnelMesh.SetVertices(v); funnelMesh.SetColors(c); funnelMesh.SetTriangles(t, 0);
            funnelMesh.RecalculateBounds();
            return funnelMesh;
        }

        Opening MakeOpening(int hi)
        {
            if (funnelShader == null) funnelShader = Shader.Find("Sprites/Default");
            if (funnelShader == null) return null;
            var go = new GameObject("TouchOpening_" + (hi == 0 ? "anus" : "pussy"));
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<MeshFilter>().sharedMesh = FunnelMesh();
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var mat = new Material(funnelShader) { renderQueue = 3000 };
            mr.sharedMaterial = mat;
            mr.enabled = false;
            return new Opening { Go = go, R = mr, Mat = mat };
        }

        void PlaceOpenings(Hole[] hs, float amount, bool tint)
        {
            float k = Scale;
            for (int hi = 0; hi < 2; hi++)
            {
                var hole = hs.FirstOrDefault(x => x.Anal == (hi == 0));
                float sp = lipNow[hi, LSpread] * amount;
                bool show = tint && hole != null && hole.FromMesh && sp > 0.03f && lipMeshes.Count > 0;
                var o = openings[hi];
                if (!show) { if (o != null && o.R != null) o.R.enabled = false; continue; }
                if (o == null || o.Go == null) o = openings[hi] = MakeOpening(hi);
                if (o == null) continue;
                var E = HoleEntry(hole); var A = HoleAxis(hole);
                var L = Vector3.ProjectOnPlane(left, A).normalized;
                var F = Vector3.Cross(A, L).normalized;
                float rx = (0.0015f + (hole.Anal ? 0.005f : 0.006f) * sp) * k;
                float ry = hole.Anal ? rx : (0.004f + 0.009f * sp) * k;
                // Rim just outside the entry, the dark middle just above the sunk-in skin (the spread sinks it 6 mm at 1).
                var t = o.Go.transform;
                t.position = E - A * (0.001f * k);
                t.rotation = Quaternion.LookRotation(A, F); // x = sideways, y = along the slit, z = into her
                t.localScale = new Vector3(rx, ry, 0.004f * k * Mathf.Clamp01(sp));
                if (lipLayer >= 0) o.Go.layer = lipLayer;
                o.Mat.color = new Color(1f, 1f, 1f, 0.85f * Smooth01(sp * 2.5f));
                o.R.enabled = true;
            }
        }

        void HideOpenings()
        {
            foreach (var o in openings) if (o != null && o.R != null) o.R.enabled = false;
        }

        void DestroyLips()
        {
            for (int i = 0; i < openings.Length; i++)
            {
                if (openings[i] == null) continue;
                if (openings[i].Go != null) UnityEngine.Object.Destroy(openings[i].Go);
                if (openings[i].Mat != null) UnityEngine.Object.Destroy(openings[i].Mat);
                openings[i] = null;
            }
        }
    }
}
