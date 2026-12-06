// Skin — her real surface near a point, from the skinned meshes as they are posed right now.
//
//   * A grab samples the mesh vertices around the palm once (BakeMesh of the renderers near it) and keeps them,
//     with their normals, in the space of the bone the grab moves with. The hand snaps onto the nearest one, and
//     its fingers curl until they reach the sampled surface (not the rough hit zone), so they wrap her foot, thigh
//     or neck as it actually is.
//   * The same baking finds her openings once per model (Body.FindHoles).

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Touch
{
    static class Skin
    {
        /// <summary>A patch of her surface, stored in Ref's space.</summary>
        public class Patch
        {
            public Transform Ref;
            public Vector3[] P, N;
            public int Count { get { return P != null ? P.Length : 0; } }

            /// <summary>Nearest sampled point to p (world) and its outward normal (world). False when empty.</summary>
            public bool Nearest(Vector3 p, Vector3 shift, out Vector3 at, out Vector3 normal)
            {
                at = p; normal = Vector3.up;
                if (Ref == null || Count == 0) return false;
                var q = Ref.InverseTransformPoint(p - shift);
                int best = -1; float bd = float.MaxValue;
                for (int i = 0; i < P.Length; i++)
                {
                    float d = (P[i] - q).sqrMagnitude;
                    if (d < bd) { bd = d; best = i; }
                }
                at = Ref.TransformPoint(P[best]) + shift;
                normal = Ref.TransformDirection(N[best]).normalized;
                return true;
            }

            /// <summary>How far p (world) is outside her surface (negative = inside), from the nearest few samples.</summary>
            public float Outside(Vector3 p, Vector3 shift)
            {
                if (Ref == null || Count == 0) return 1f;
                var q = Ref.InverseTransformPoint(p - shift);
                // The nearest three, averaged: one vertex alone gives a bumpy surface between vertices.
                int i0 = -1, i1 = -1, i2 = -1; float d0 = float.MaxValue, d1 = float.MaxValue, d2 = float.MaxValue;
                for (int i = 0; i < P.Length; i++)
                {
                    float d = (P[i] - q).sqrMagnitude;
                    if (d < d0) { d2 = d1; i2 = i1; d1 = d0; i1 = i0; d0 = d; i0 = i; }
                    else if (d < d1) { d2 = d1; i2 = i1; d1 = d; i1 = i; }
                    else if (d < d2) { d2 = d; i2 = i; }
                }
                float sum = 0f, wsum = 0f;
                foreach (var i in new[] { i0, i1, i2 })
                {
                    if (i < 0) continue;
                    float w = 1f / (0.0001f + (P[i] - q).magnitude);
                    sum += Vector3.Dot(q - P[i], N[i]) * w; wsum += w;
                }
                float local = wsum > 0f ? sum / wsum : 1f;
                return local * Scale(Ref);
            }
        }

        static Mesh baked;

        // Which vertices a mesh draws now. A mod can hide parts of a mesh by emptying
        // their triangles, but the vertices stay and BakeMesh returns them: skip those.
        class DrawnInfo { public long Sig; public bool[] Used; }
        static readonly Dictionary<int, DrawnInfo> drawn = new Dictionary<int, DrawnInfo>();

        /// <summary>True for each vertex some triangle uses now; null = all (unreadable mesh).</summary>
        public static bool[] Drawn(Mesh m)
        {
            if (m == null || !m.isReadable) return null;
            long sig = m.subMeshCount;
            for (int s = 0; s < m.subMeshCount; s++) sig = sig * 1000003L + (long)m.GetIndexCount(s);
            DrawnInfo d;
            if (drawn.TryGetValue(m.GetInstanceID(), out d) && d.Sig == sig && d.Used.Length == m.vertexCount) return d.Used;
            var used = new bool[m.vertexCount];
            for (int s = 0; s < m.subMeshCount; s++)
                foreach (var i in m.GetIndices(s)) if (i >= 0 && i < used.Length) used[i] = true;
            drawn[m.GetInstanceID()] = new DrawnInfo { Sig = sig, Used = used };
            return used;
        }

        /// <summary>Her visible skinned meshes (enabled and active), whatever she's wearing.</summary>
        public static List<SkinnedMeshRenderer> Renderers(GameObject go)
        {
            return go.GetComponentsInChildren<SkinnedMeshRenderer>(false)
                .Where(r => r != null && r.enabled && r.sharedMesh != null && r.gameObject.activeInHierarchy && !r.name.StartsWith("Touch", StringComparison.Ordinal))
                .ToList();
        }

        /// <summary>
        /// Sample her surface within radius of center (world), keep at most max points, stored in reference's space.
        /// Points whose normal faces away from 'facing' (if given) are skipped: the far side of a limb isn't grabbed.
        /// </summary>
        public static Patch Sample(GameObject go, Vector3 center, float radius, Transform reference, int max = 700, Func<SkinnedMeshRenderer, bool> which = null)
        {
            var pts = new List<Vector3>(); var nrm = new List<Vector3>();
            if (baked == null) baked = new Mesh();
            float r2 = radius * radius;
            foreach (var r in Renderers(go))
            {
                if (which != null && !which(r)) continue;
                if (r.bounds.SqrDistance(center) > r2) continue;
                try { r.BakeMesh(baked); }
                catch { continue; }
                var v = baked.vertices; var n = baked.normals;
                if (n == null || n.Length != v.Length) continue;
                var m = Baked.ToWorld(r, baked);
                var used = Drawn(r.sharedMesh);
                if (used != null && used.Length != v.Length) used = null;
                for (int i = 0; i < v.Length; i++)
                {
                    if (used != null && !used[i]) continue;
                    var w = m.MultiplyPoint3x4(v[i]);
                    if ((w - center).sqrMagnitude > r2) continue;
                    pts.Add(w); nrm.Add(m.MultiplyVector(n[i]).normalized);
                }
            }
            // Thin out evenly when there are too many (the nearest ones matter most, so keep every k-th by distance).
            if (pts.Count > max)
            {
                var order = Enumerable.Range(0, pts.Count).OrderBy(i => (pts[i] - center).sqrMagnitude).ToList();
                var keep = new List<int>();
                int near = max / 2;
                keep.AddRange(order.Take(near));
                int rest = order.Count - near, step = Mathf.Max(1, rest / (max - near));
                for (int k = near; k < order.Count && keep.Count < max; k += step) keep.Add(order[k]);
                pts = keep.Select(i => pts[i]).ToList(); nrm = keep.Select(i => nrm[i]).ToList();
            }
            var patch = new Patch { Ref = reference, P = new Vector3[pts.Count], N = new Vector3[pts.Count] };
            for (int i = 0; i < pts.Count; i++)
            {
                patch.P[i] = reference.InverseTransformPoint(pts[i]);
                patch.N[i] = reference.InverseTransformDirection(nrm[i]).normalized;
            }
            return patch;
        }

        /// <summary>Every vertex (world) and normal of the renderers picked, as they are posed now.</summary>
        public static void All(GameObject go, Func<SkinnedMeshRenderer, bool> which, List<Vector3> pts, List<Vector3> nrm)
        {
            if (baked == null) baked = new Mesh();
            foreach (var r in Renderers(go))
            {
                if (!which(r)) continue;
                try { r.BakeMesh(baked); }
                catch { continue; }
                var v = baked.vertices; var n = baked.normals;
                if (n == null || n.Length != v.Length) continue;
                var m = Baked.ToWorld(r, baked);
                var used = Drawn(r.sharedMesh);
                if (used != null && used.Length != v.Length) used = null;
                for (int i = 0; i < v.Length; i++) { if (used != null && !used[i]) continue; pts.Add(m.MultiplyPoint3x4(v[i])); nrm.Add(m.MultiplyVector(n[i]).normalized); }
            }
        }

        public static float Scale(Transform t)
        {
            var s = t.lossyScale;
            return Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }
    }
}
