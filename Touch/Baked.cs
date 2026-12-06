// Baked — where a SkinnedMeshRenderer.BakeMesh result sits in the world.
//
// BakeMesh (without useScale) gives vertices relative to the renderer's position and rotation, with its scale
// already in them, so position+rotation is the matrix to world. Checked on a scaled renderer (the end screen's
// DemoFinish/Char3 is 6.1x). Kept as a check for
// scaled renderers: vertices bound fully to one bone must land near it; the candidate (position+rotation, or the
// full localToWorld) that puts them closer is used. Unscaled renderers skip the check (both are the same).

using System.Collections.Generic;
using UnityEngine;

namespace Touch
{
    public static class Baked
    {
        /// <summary>Matrix from a just-baked mesh's vertices (BakeMesh(baked)) of r to world space.</summary>
        public static Matrix4x4 ToWorld(SkinnedMeshRenderer r, Mesh baked)
        {
            var plain = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
            var ls = r.transform.lossyScale;
            if (Mathf.Abs(ls.x - 1f) < 0.01f && Mathf.Abs(ls.y - 1f) < 0.01f && Mathf.Abs(ls.z - 1f) < 0.01f) return plain; // the same either way
            var full = r.transform.localToWorldMatrix;
            Choice ch;
            if (chosen.TryGetValue(r, out ch) && ch.Scale == ls) return ch.Full ? full : plain;
            var bones = r.bones;
            var bw = r.sharedMesh != null ? r.sharedMesh.boneWeights : null;
            var v = baked.vertices;
            if (bones == null || bw == null || bw.Length != v.Length) return plain;
            // Compare against each bone's average spot: skin bound to a bone lies around it, at some distance.
            var sum = new Dictionary<int, Vector3>[] { new Dictionary<int, Vector3>(), new Dictionary<int, Vector3>() };
            var count = new Dictionary<int, int>();
            int step = Mathf.Max(1, v.Length / 4000);
            for (int i = 0; i < v.Length; i += step)
            {
                var w = bw[i];
                if (w.weight0 < 0.99f || w.boneIndex0 < 0 || w.boneIndex0 >= bones.Length || bones[w.boneIndex0] == null) continue;
                int b = w.boneIndex0;
                Vector3 a;
                sum[0][b] = (sum[0].TryGetValue(b, out a) ? a : Vector3.zero) + plain.MultiplyPoint3x4(v[i]);
                sum[1][b] = (sum[1].TryGetValue(b, out a) ? a : Vector3.zero) + full.MultiplyPoint3x4(v[i]);
                int n; count[b] = (count.TryGetValue(b, out n) ? n : 0) + 1;
            }
            if (count.Count == 0) return plain;
            float errPlain = 0f, errFull = 0f;
            foreach (var kv in count)
            {
                var bp = bones[kv.Key].position;
                errPlain += (sum[0][kv.Key] / kv.Value - bp).magnitude;
                errFull += (sum[1][kv.Key] / kv.Value - bp).magnitude;
            }
            bool useFull = errFull < errPlain;
            chosen[r] = new Choice { Scale = ls, Full = useFull };
            if (logged.Add(r))
                TouchPlugin.Log.LogInfo(string.Format("Baked mesh {0} (scale {1}): bone fit {2:F3} m without scale, {3:F3} m with; using {4}.",
                    r.name, ls.ToString("F3"), errPlain / count.Count, errFull / count.Count, useFull ? "the scale" : "no scale"));
            return useFull ? full : plain;
        }

        static readonly HashSet<SkinnedMeshRenderer> logged = new HashSet<SkinnedMeshRenderer>();
        struct Choice { public Vector3 Scale; public bool Full; }
        static readonly Dictionary<SkinnedMeshRenderer, Choice> chosen = new Dictionary<SkinnedMeshRenderer, Choice>();
    }
}
