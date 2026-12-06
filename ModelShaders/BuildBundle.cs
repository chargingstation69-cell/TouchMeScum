// Editor script run by build.ps1 in Unity batch mode: compiles Assets/Shaders into modelshaders.bundle.
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class BuildBundle
{
    public static void Build()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        var paths = Directory.GetFiles("Assets/Shaders", "*.shader").Select(p => p.Replace('\\', '/')).ToArray();
        bool failed = false;
        foreach (var p in paths)
        {
            var s = AssetDatabase.LoadAssetAtPath<Shader>(p);
            if (s == null) { Debug.LogError("[ModelShaders] couldn't import " + p); failed = true; continue; }
            foreach (var m in ShaderUtil.GetShaderMessages(s))
            {
                var line = "[ModelShaders] " + s.name + " " + m.severity + ": " + m.message + " (" + m.file + ":" + m.line + ", " + m.platform + ")";
                if (m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) { Debug.LogError(line); failed = true; }
                else Debug.LogWarning(line);
            }
            Debug.Log("[ModelShaders] " + s.name + " ok");
        }
        if (failed) { EditorApplication.Exit(2); return; }

        Directory.CreateDirectory("Build");
        var build = new AssetBundleBuild { assetBundleName = "modelshaders.bundle", assetNames = paths };
        var manifest = BuildPipeline.BuildAssetBundles("Build", new[] { build },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        if (manifest == null) { Debug.LogError("[ModelShaders] bundle build failed"); EditorApplication.Exit(1); return; }
        Debug.Log("[ModelShaders] built Build/modelshaders.bundle with " + paths.Length + " shader(s)");
    }
}
