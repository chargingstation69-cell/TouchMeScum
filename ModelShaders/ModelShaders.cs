// Model Shaders — FX shaders for the character (cel shading, and the Touch handprints and dents).
//
// Shaders are written in mods\ModelShaders\Shaders\*.shader, compiled into an AssetBundle by build.ps1
// (Unity 2022.3 in batch mode) and loaded from BepInEx\config\ModelShaders\modelshaders.bundle.
//
// The plugin swaps the shader IN PLACE on every material of each character instead of replacing materials, so it never fights other code that manages which
// materials a renderer has. MToon property names (_MainTex, _Color, _Cutoff, _ShadeColor, _EmissionMap...)
// carry straight over; the original blend/cull/z-write state is copied into the shader's _Fx* properties.
//
// Keys: ] cycles Off -> each FX shader. [ reloads the bundle from disk (rebuild with build.ps1 -BundleOnly
// while the game runs, then press [).
//
// VR only, like Touch: off in a NO VR launch (-novr) or when VSVRMod2 runs without VR. Tunables in BepInEx\config\modelshaders.cfg apply as soon as the
// file is saved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.Mono;
using UnityEngine;
using VRM;

namespace ModelShaders
{
    [BepInPlugin("modelshaders", "Model Shaders", "0.1.0")]
    [BepInDependency("VSVRMod2")]
    public class ModelShadersPlugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;

        ConfigEntry<string> cfgLook, cfgExclude, cfgPrint;
        ConfigEntry<KeyCode> cfgNextKey, cfgReloadKey;
        readonly List<KeyValuePair<string, Action>> globals = new List<KeyValuePair<string, Action>>();

        string bundlePath;
        AssetBundle bundle;
        readonly Dictionary<string, Shader> shaders = new Dictionary<string, Shader>();

        class Orig { public Shader Shader; public int Queue; }
        readonly Dictionary<Material, Orig> origs = new Dictionary<Material, Orig>();
        readonly Dictionary<string, Orig> origByName = new Dictionary<string, Orig>();
        readonly HashSet<string> seenShaders = new HashSet<string>();

        float nextScan;
        DateTime cfgStamp;
        string toast; float toastUntil;
        GUIStyle toastStyle;

#if DESKTOP_TEST
        const bool DesktopTest = true; // build.ps1 -DesktopTest: runs without VR, for testing on a monitor only
#else
        const bool DesktopTest = false;
#endif

        void Awake()
        {
            Log = Logger;
            if (!DesktopTest && Environment.GetCommandLineArgs().Any(a => a.Equals("-novr", StringComparison.OrdinalIgnoreCase)))
            {
                Log.LogInfo("Model Shaders is VR only: off in this NO VR launch.");
                enabled = false;
                return;
            }
            var dir = Path.Combine(Paths.ConfigPath, "ModelShaders");
            Directory.CreateDirectory(dir);
            bundlePath = Path.Combine(dir, "modelshaders.bundle");

            cfgLook = Config.Bind("General", "Look", "FX/Cel", "Shader put on the character's materials: Off, or the name of a shader in the bundle (FX/Cel, FX/Glossy, FX/Hologram...).");
            cfgExclude = Config.Bind("General", "Exclude", "", "Comma-separated words: renderers whose name, or any parent's name, contains one of them keep their own shader.");
            cfgPrint = Config.Bind("General", "Handprint materials", "SKIN", "Comma-separated words: materials whose name contains one of them (and the game's own body skin) can show the Touch handprint.");
            cfgNextKey = Config.Bind("Keys", "Next look", KeyCode.RightBracket, "Cycle Off -> each shader in the bundle.");
            cfgReloadKey = Config.Bind("Keys", "Reload shaders", KeyCode.LeftBracket, "Reload the shader bundle from disk (after rebuilding it).");

            // Tunables: global shader properties. Colors are "r, g, b, a".
            Col("Shared", "Rim color", "1, 0.85, 0.92, 0.55", "_Fx_RimColor", "Rim light color; a = strength.");
            Num("Shared", "Rim power", 3.5f, "_Fx_RimPower", "Higher = thinner rim.");
            Col("Shared", "Shadow color", "0.72, 0.6, 0.78, 0.5", "_Fx_ShadowColor", "Multiplies the albedo in shadow; a = how much to use the model's own MToon shade color instead.");
            Num("Shared", "Ambient", 0.55f, "_Fx_Ambient", "How much of the scene's ambient light is added.");
            Col("Shared", "Specular color", "1, 0.95, 0.95, 0.35", "_Fx_SpecColor", "Specular highlight color; a = strength.");
            Num("Cel", "Shadow threshold", 0.0f, "_Fx_ShadowThreshold", "N·L where light turns to shadow (-1..1).");
            Num("Cel", "Shadow softness", 0.03f, "_Fx_ShadowSoftness", "Blur of the light/shadow edge.");
            Num("Cel", "Bands", 1f, "_Fx_Bands", "Light steps: 1 = two-tone, 2-4 = stepped gradient.");
            Num("Cel", "Specular size", 0.03f, "_Fx_SpecSize", "Size of the hard highlight (0 = none).");
            Num("Cel", "Outline width", 1.5f, "_Fx_OutlineWidth", "Outline width in pixels (0 = off).");
            Col("Cel", "Outline color", "0.35, 0.22, 0.3, 0", "_Fx_OutlineColor", "Multiplies the albedo; a = how much the plain color replaces it.");
            Col("Glossy", "Subsurface color", "1, 0.35, 0.25, 0.35", "_Fx_SSSColor", "Warm glow along the shadow edge; a = strength.");
            Num("Glossy", "Gloss", 0.65f, "_Fx_Gloss", "0 = broad sheen, 1 = tight wet highlight.");
            Col("Hologram", "Color", "0.3, 0.9, 1, 1", "_Fx_HoloColor", "Hologram tint; a = brightness.");
            Num("Hologram", "Scanline density", 60f, "_Fx_ScanDensity", "Scanlines per meter (x 1/2π).");
            Num("Hologram", "Scanline speed", 4f, "_Fx_ScanSpeed", "Scroll speed.");
            Num("Hologram", "Flicker", 0.5f, "_Fx_Flicker", "Flicker and glitch amount (0 = steady).");

            PushGlobals();
            cfgStamp = File.Exists(Config.ConfigFilePath) ? File.GetLastWriteTimeUtc(Config.ConfigFilePath) : DateTime.MinValue;
            Log.LogInfo("Graphics: " + SystemInfo.graphicsDeviceType + ", color space " + QualitySettings.activeColorSpace);
            LoadBundle();
        }

        // ---------------- config / globals ----------------

        void Num(string section, string key, float def, string prop, string desc)
        {
            var e = Config.Bind(section, key, def, desc);
            Action push = () => Shader.SetGlobalFloat(prop, e.Value);
            globals.Add(new KeyValuePair<string, Action>(prop, push));
            e.SettingChanged += (s, a) => push();
        }

        void Col(string section, string key, string def, string prop, string desc)
        {
            var e = Config.Bind(section, key, def, desc);
            Action push = () => Shader.SetGlobalColor(prop, ParseColor(e.Value, ParseColor(def, Color.white)));
            globals.Add(new KeyValuePair<string, Action>(prop, push));
            e.SettingChanged += (s, a) => push();
        }

        static Color ParseColor(string s, Color fallback)
        {
            var p = (s ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            var v = new float[] { 1, 1, 1, 1 };
            if (p.Length < 3) return fallback;
            for (int i = 0; i < p.Length && i < 4; i++)
                if (!float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return fallback;
            return new Color(v[0], v[1], v[2], v[3]);
        }

        void PushGlobals() { foreach (var g in globals) g.Value(); }

        void WatchConfig()
        {
            if (!File.Exists(Config.ConfigFilePath)) return;
            var t = File.GetLastWriteTimeUtc(Config.ConfigFilePath);
            if (t == cfgStamp) return;
            cfgStamp = t;
            var look = cfgLook.Value;
            try { Config.Reload(); } catch (Exception e) { Log.LogWarning("Config reload failed: " + e.Message); return; }
            PushGlobals();
            if (cfgLook.Value != look) { RestoreAll(); Toast(cfgLook.Value); }
            nextScan = 0;
            Log.LogInfo("Config reloaded.");
        }

        // ---------------- bundle ----------------

        void LoadBundle()
        {
            shaders.Clear();
            if (!File.Exists(bundlePath)) { Log.LogWarning("No shader bundle at " + bundlePath + " — run mods\\ModelShaders\\build.ps1."); return; }
            try
            {
                // From memory so the file isn't locked and can be rebuilt while the game runs.
                bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(bundlePath));
                if (bundle == null) { Log.LogError("Couldn't load " + bundlePath); return; }
                foreach (var s in bundle.LoadAllAssets<Shader>())
                {
                    shaders[s.name] = s;
                    Log.LogInfo("Shader " + s.name + (s.isSupported ? "" : " — NOT SUPPORTED on " + SystemInfo.graphicsDeviceType));
                }
            }
            catch (Exception e) { Log.LogError("Loading shader bundle failed: " + e); }
        }

        void ReloadBundle()
        {
            RestoreAll();
            if (bundle != null) { bundle.Unload(true); bundle = null; }
            LoadBundle();
            PushGlobals();
            nextScan = 0;
            Toast("Reloaded: " + shaders.Count + " shader(s)");
        }

        List<string> Looks()
        {
            var l = new List<string> { "Off" };
            l.AddRange(shaders.Keys.OrderBy(k => k, StringComparer.Ordinal));
            return l;
        }

        // ---------------- loop ----------------

        /// <summary>After every plugin's Awake: VSVRMod2 has decided by now whether the game runs in VR.</summary>
        void Start()
        {
            var vr = HarmonyLib.AccessTools.TypeByName("VSVRMod2.VSVRMod");
            var noVR = vr != null ? HarmonyLib.AccessTools.Field(vr, "noVR") : null;
            bool off = false;
            try { off = noVR != null && noVR.IsStatic && (bool)noVR.GetValue(null); } catch { }
            if (vr == null || (off && !DesktopTest))
            {
                Log.LogInfo("Model Shaders is VR only: " + (vr == null ? "VSVRMod2 isn't loaded" : "VSVRMod2 is running without VR") + ", so it stays off.");
                enabled = false;
            }
        }

        void Update()
        {
            if (Input.GetKeyDown(cfgNextKey.Value))
            {
                var looks = Looks();
                int i = looks.IndexOf(cfgLook.Value);
                cfgLook.Value = looks[(i + 1) % looks.Count];
                RestoreAll();
                nextScan = 0;
                Toast(cfgLook.Value);
                Log.LogInfo("Look -> " + cfgLook.Value);
                cfgStamp = File.Exists(Config.ConfigFilePath) ? File.GetLastWriteTimeUtc(Config.ConfigFilePath) : cfgStamp; // our own save
            }
            if (Input.GetKeyDown(cfgReloadKey.Value)) ReloadBundle();

            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 1f;
                WatchConfig();
                Shader target;
                if (cfgLook.Value != "Off" && shaders.TryGetValue(cfgLook.Value, out target) && target != null)
                    ApplyAll(target);
            }
        }

        void Toast(string s) { toast = s; toastUntil = Time.unscaledTime + 2.5f; }

        void OnGUI()
        {
            if (toast == null || Time.unscaledTime > toastUntil) return;
            if (toastStyle == null) toastStyle = new GUIStyle(GUI.skin.label) { fontSize = 24 };
            var r = new Rect(20, 20, 800, 40);
            GUI.color = Color.black; GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), "Shader: " + toast, toastStyle);
            GUI.color = Color.white; GUI.Label(r, "Shader: " + toast, toastStyle);
        }

        // ---------------- swapping ----------------

        static IEnumerable<GameObject> Characters()
        {
            return Resources.FindObjectsOfTypeAll<VRMMeta>()
                .Select(m => m.gameObject)
                .Where(g => g.scene.IsValid() && g.transform.Find("Face") != null && g.transform.Find("Body") != null && g.GetComponent<Animator>() != null);
        }

        bool Excluded(Transform t, Transform root, string[] words)
        {
            if (words.Length == 0) return false;
            for (; t != null; t = t.parent)
            {
                foreach (var w in words) if (t.name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (t == root) break;
            }
            return false;
        }

        void ApplyAll(Shader target)
        {
            var words = cfgExclude.Value.Split(',').Select(w => w.Trim()).Where(w => w.Length > 0).ToArray();
            int swapped = 0;
            foreach (var ch in Characters())
                foreach (var r in ch.GetComponentsInChildren<Renderer>(true))
                {
                    if (!(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                    if (Excluded(r.transform, ch.transform, words)) continue;
                    foreach (var m in r.sharedMaterials) if (Apply(m, target)) swapped++;
                }
            if (swapped > 0) Log.LogInfo("Put " + target.name + " on " + swapped + " material(s).");
        }

        static bool IsFx(Shader s) { return s != null && s.name.StartsWith("FX/"); }
        static string BaseName(string n) { return n.Replace(" (Instance)", "").Trim(); }

        bool Apply(Material m, Shader target)
        {
            if (m == null) return false;
            if (m.shader == target) return false;
            if (IsFx(m.shader) || m.shader == null)
            {
                // A copy the game made of one of ours, or switching between FX looks.
                Orig o;
                if (!origs.ContainsKey(m) && origByName.TryGetValue(BaseName(m.name), out o)) origs[m] = o;
                int q = m.renderQueue;
                m.shader = target;
                m.renderQueue = q;
                m.SetFloat("_FxPrint", PrintsOn(m) ? 1 : 0);
                return true;
            }

            var orig = new Orig { Shader = m.shader, Queue = m.renderQueue };
            origs[m] = orig;
            origByName[BaseName(m.name)] = orig;

            // Read render state from the original shader's properties (MToon names), else guess from the queue.
            int queue = m.renderQueue;
            // The game's body skin (Toony Colors Pro 2 SkinShader): layered textures, always opaque.
            bool skin = m.HasProperty("_SkinLayer");
            bool blended = queue >= 2900 && !skin;
            bool hasBlend = m.HasProperty("_SrcBlend") && m.HasProperty("_DstBlend") && !skin;
            float src = hasBlend ? m.GetFloat("_SrcBlend") : (blended ? 5 : 1);   // SrcAlpha : One
            float dst = hasBlend ? m.GetFloat("_DstBlend") : (blended ? 10 : 0);  // OneMinusSrcAlpha : Zero
            float zw = m.HasProperty("_ZWrite") && !skin ? m.GetFloat("_ZWrite") : (blended ? 0 : 1);
            float cull = m.HasProperty("_CullMode") ? m.GetFloat("_CullMode") : m.HasProperty("_Cull") ? m.GetFloat("_Cull") : 0;
            bool alphaTest = !skin && (m.IsKeywordEnabled("_ALPHATEST_ON") || (queue >= 2450 && queue < 2900));
            Texture main = skin ? null : MainTexOf(m);
            bool needColor = !m.HasProperty("_Color");
            Color baseColor = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;

            m.shader = target;
            m.renderQueue = queue;
            m.SetFloat("_FxSrc", src);
            m.SetFloat("_FxDst", dst);
            m.SetFloat("_FxZWrite", zw);
            m.SetFloat("_FxCull", cull);
            m.SetFloat("_FxAlphaTest", alphaTest ? 1 : 0);
            m.SetFloat("_FxSkin", skin ? 1 : 0);
            m.SetFloat("_FxPrint", PrintsOn(m) ? 1 : 0);
            if (m.GetTexture("_MainTex") == null && main != null) m.SetTexture("_MainTex", main);
            if (needColor) m.SetColor("_Color", baseColor);
            if (seenShaders.Add(orig.Shader.name))
                Log.LogInfo(string.Format("First {0} material ({1}): queue {2}, blend {3}/{4}, zwrite {5}, cull {6}, alphatest {7}, skin {8}, main {9}",
                    orig.Shader.name, m.name, queue, src, dst, zw, cull, alphaTest, skin, main != null ? main.name : "-"));
            return true;
        }

        /// <summary>Skin that can show the Touch handprint: the game's body skin, or a material named like one.</summary>
        bool PrintsOn(Material m)
        {
            if (m.HasProperty("_FxSkin") && m.GetFloat("_FxSkin") > 0.5f) return true;
            foreach (var w in cfgPrint.Value.Split(','))
            {
                var t = w.Trim();
                if (t.Length > 0 && m.name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        static Texture MainTexOf(Material m)
        {
            if (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) return m.GetTexture("_MainTex");
            if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) return m.GetTexture("_BaseMap");
            var sh = m.shader;
            for (int i = 0; i < sh.GetPropertyCount(); i++)
                if (sh.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Texture)
                {
                    var t = m.GetTexture(sh.GetPropertyName(i));
                    if (t != null) return t;
                }
            return null;
        }

        void RestoreAll()
        {
            int n = 0;
            foreach (var kv in origs)
            {
                if (kv.Key == null || kv.Value.Shader == null) continue;
                kv.Key.shader = kv.Value.Shader;
                kv.Key.renderQueue = kv.Value.Queue;
                n++;
            }
            // Game-made copies we never saw directly: anything still on an FX shader under a character.
            foreach (var ch in Characters())
                foreach (var r in ch.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        Orig o;
                        if (m != null && (IsFx(m.shader) || m.shader == null) && origByName.TryGetValue(BaseName(m.name), out o) && o.Shader != null)
                        { int q = o.Queue; m.shader = o.Shader; m.renderQueue = q; n++; }
                    }
            origs.Clear();
            origByName.Clear();
            if (n > 0) Log.LogInfo("Restored original shaders on " + n + " material(s).");
        }

        void OnDestroy() { RestoreAll(); }
    }
}
