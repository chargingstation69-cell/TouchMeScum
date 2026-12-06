// Test pictures (desktop testing, with Auto-continue on): a small JPG of the screen partway through each test grab,
// once per touch scene and part, so the grabs can be looked at afterwards without timing screenshots by hand.
// Saved to BepInEx\TouchShots\<date_time>\<scene>_<part>.jpg, 960 px wide, at most 200 per run.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace Touch
{
    static class Shots
    {
        const int Max = 200, Width = 960;
        static readonly HashSet<string> taken = new HashSet<string>();
        static int count;
        static string dir;

        /// <summary>Take a picture after delay seconds (real time), named after the current touch scene and what.</summary>
        public static void Schedule(MonoBehaviour host, string what, float delay)
        {
            if (host == null || count >= Max) return;
            var key = (TouchEvents.ActiveName ?? (Permission.NoTouching ? "HandsOff" : "NoScene")) + "_" + what;
            if (!taken.Add(key)) return;
            count++;
            host.StartCoroutine(Take(key, delay));
        }

        static string Dir()
        {
            if (dir == null)
            {
                dir = Path.Combine(Paths.BepInExRootPath, "TouchShots", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                Directory.CreateDirectory(dir);
            }
            return dir;
        }

        // --- Close-ups of her opening, from a camera of our own (the game's camera can't get that close) -----------

        static Camera closeCam;
        static RenderTexture closeRt;
        const int CloseW = 640, CloseH = 480;

        /// <summary>
        /// Two close-up pictures of an opening after delay seconds: from her front (pussy) or back (anus), a little
        /// to the side and below, and from straight below along the opening's axis. Only her body and the dark
        /// opening show (clothes, hair, hit zones and the ghost hands are hidden while it renders). With what her lips are doing then in the log.
        /// </summary>
        public static void CloseUp(MonoBehaviour host, Body b, Hole h, string what, float delay, bool hand = false)
        {
            if (host == null || b == null || h == null || count >= Max) return;
            var key = (TouchEvents.ActiveName ?? "Free") + "_" + h.Name + "_" + what + (hand ? "_hand" : "");
            if (!taken.Add(key)) return;
            count += 2;
            host.StartCoroutine(TakeCloseUp(key, b, h, delay, hand));
        }

        /// <summary>Her meshes that show in a close-up: her body, and her face for her mouth.</summary>
        static bool Shown(Renderer r, Hole h)
        {
            return r.name.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0 || (h.Mouth && r.name == "Face");
        }

        static IEnumerator TakeCloseUp(string key, Body b, Hole h, float delay, bool hand)
        {
            if (delay > 0f) yield return new WaitForSecondsRealtime(delay);
            yield return new WaitForEndOfFrame();
            if (b.Go == null || b.HipsBone == null) yield break;
            Texture2D tex = null;
            try
            {
                if (closeCam == null)
                {
                    var go = new GameObject("TouchCloseUpCamera");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    closeCam = go.AddComponent<Camera>();
                    closeCam.enabled = false;
                    closeCam.clearFlags = CameraClearFlags.SolidColor;
                    closeCam.backgroundColor = new Color(0.22f, 0.24f, 0.3f);
                    closeCam.fieldOfView = 38f;
                    closeCam.nearClipPlane = 0.005f;
                    closeCam.farClipPlane = 3f;
                }
                if (closeRt == null) { closeRt = new RenderTexture(CloseW, CloseH, 24); closeRt.antiAliasing = 2; }
                int mask = 1 << TouchPlugin.HandLayer(b);
                foreach (var r in b.Go.GetComponentsInChildren<Renderer>(false)) if (r != null && r.enabled) mask |= 1 << r.gameObject.layer;
                closeCam.cullingMask = mask;
                closeCam.targetTexture = closeRt;

                float k = b.Scale;
                var E = b.HoleEntry(h); var A = b.HoleAxis(h);
                var side = h.Mouth ? b.HeadUp : h.Anal ? -b.Fwd : b.Fwd;
                var leftDir = h.Mouth ? b.HeadLeft : b.LeftDir;
                // Nine directions around the way a finger comes in; the two least blocked by her own body (thighs,
                // cheeks) are used.
                var pts = new List<Vector3>(); var nrm = new List<Vector3>();
                Skin.All(b.Go, r => Shown(r, h), pts, nrm);
                // Further back with the hand in the picture (its fingers and palm), and for her whole mouth.
                float dist = (hand ? 0.3f : h.Mouth ? 0.13f : 0.11f) * k, clear = (hand ? 0.03f : 0.008f) * k, skip = 0.025f * k;
                var cands = new List<Vector3>();
                if (hand)
                {
                    // The hand from the side (across the finger, so the fingers' bends show), and from in front of the palm.
                    foreach (var sx in new[] { -1f, 1f })
                        foreach (var sy in new[] { 0f, 0.5f })
                            cands.Add((leftDir * sx - A * 0.35f + side * sy).normalized);
                    cands.Add((side - A * 0.4f).normalized);
                }
                else
                    foreach (var sx in new[] { -1f, 0f, 1f })
                        foreach (var sy in new[] { -1f, 0f, 1f })
                            cands.Add((-A + leftDir * (0.45f * sx) + side * (0.5f * sy)).normalized);
                var scored = cands.Select(dir =>
                {
                    var cam = E + dir * dist;
                    int hits = 0;
                    foreach (var p in pts)
                    {
                        var d = p - cam;
                        float t = Vector3.Dot(d, -dir);
                        if (t < 0f || t > dist - skip) continue;
                        if ((d - (-dir) * t).sqrMagnitude < clear * clear) hits++;
                    }
                    return new { Dir = dir, Hits = hits };
                }).OrderBy(x => x.Hits).Take(2).ToList();
                var views = scored.Select((x, i) => new { Name = i == 0 ? "a" : "b", Dir = x.Dir, Up = h.Mouth ? b.HeadUp : h.Anal ? b.Up : b.Fwd, Hits = x.Hits }).ToList();
                tex = new Texture2D(CloseW, CloseH, TextureFormat.RGB24, false);
                // Only her body shows in the close-ups: clothes and hair are hidden while it renders.
                var hidden = new List<Renderer>();
                foreach (var r in b.Go.GetComponentsInChildren<Renderer>(false))
                    if (r != null && r.enabled && !Shown(r, h)) { r.enabled = false; hidden.Add(r); }
                // ...and Touch's own things (hit zones, and the ghost hands unless it's a picture of the hand), except the dark opening.
                foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (r == null || !r.enabled) continue;
                    var root = r.transform.root.name;
                    if (root.StartsWith("Touch", StringComparison.Ordinal) && !root.StartsWith("TouchOpening", StringComparison.Ordinal)
                        && !(hand && root.StartsWith("Touch hand", StringComparison.Ordinal))) { r.enabled = false; hidden.Add(r); }
                }
                // The ghost hand drawn solid for its pictures.
                var handMats = new List<KeyValuePair<Material, Color>>();
                if (hand)
                    foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                        if (r != null && r.enabled && r.transform.root.name.StartsWith("Touch hand", StringComparison.Ordinal))
                            foreach (var m in r.sharedMaterials)
                                if (m != null && m.HasProperty("_Color") && !handMats.Any(p => p.Key == m)) { handMats.Add(new KeyValuePair<Material, Color>(m, m.color)); var c = m.color; c.a = 0.95f; m.color = c; }
                try
                {
                foreach (var v in views)
                {
                    var pos = E + v.Dir * dist;
                    closeCam.transform.position = pos;
                    closeCam.transform.rotation = Quaternion.LookRotation(E - pos, v.Up);
                    closeCam.Render();
                    var prev = RenderTexture.active;
                    RenderTexture.active = closeRt;
                    tex.ReadPixels(new Rect(0, 0, CloseW, CloseH), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;
                    var path = Path.Combine(Dir(), key + "_" + v.Name + ".jpg");
                    File.WriteAllBytes(path, tex.EncodeToJPG(85));
                }
                }
                finally
                {
                    foreach (var r in hidden) if (r != null) r.enabled = true;
                    foreach (var p in handMats) if (p.Key != null) p.Key.color = p.Value;
                }
                closeCam.targetTexture = null;
                TouchPlugin.Log.LogInfo(string.Format("Close-up: {0} (_a, _b; {3} and {4} vertices in the way): her {1}{2}.", Path.Combine(Dir(), key), h.Name,
                    h.Mouth ? ": " + b.MouthState() : " lips " + b.LipState(h), views[0].Hits, views.Count > 1 ? views[1].Hits : -1));
            }
            catch (Exception e) { TouchPlugin.Log.LogWarning("Close-up picture failed: " + e.Message); }
            finally { if (tex != null) UnityEngine.Object.Destroy(tex); }
        }

        static IEnumerator Take(string key, float delay)
        {
            if (delay > 0f) yield return new WaitForSecondsRealtime(delay);
            yield return new WaitForEndOfFrame();
            Texture2D full = null, small = null;
            RenderTexture rt = null;
            try
            {
                full = ScreenCapture.CaptureScreenshotAsTexture();
                int h = Mathf.Max(1, Mathf.RoundToInt(Width * (float)full.height / Mathf.Max(1, full.width)));
                rt = RenderTexture.GetTemporary(Width, h, 0);
                Graphics.Blit(full, rt);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                small = new Texture2D(Width, h, TextureFormat.RGB24, false);
                small.ReadPixels(new Rect(0, 0, Width, h), 0, 0);
                small.Apply();
                RenderTexture.active = prev;
                var path = Path.Combine(Dir(), key + ".jpg");
                File.WriteAllBytes(path, small.EncodeToJPG(80));
                TouchPlugin.Log.LogInfo("Test picture: " + path);
            }
            catch (Exception e) { TouchPlugin.Log.LogWarning("Test picture failed: " + e.Message); }
            finally
            {
                if (full != null) UnityEngine.Object.Destroy(full);
                if (small != null) UnityEngine.Object.Destroy(small);
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
