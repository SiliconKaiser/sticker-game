using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ProjectTools
{
    /// <summary>
    /// Player builds, from the Tools → Build menu or from the scripts (-executeMethod). Outputs go to local/build/
    /// (git-ignored, not synced). The scripts pass -buildTarget, so a batch build never switches targets mid-run.
    /// </summary>
    public static class BuildCommands
    {
        /// <summary>Defined in a web build that keeps the in-game full-screen toggle (left out by default).</summary>
        const string WebFullScreenToggle = "WEB_FULLSCREEN_TOGGLE";

        /// <summary>WebGL build; with -fullScreenToggle on the command line it keeps the in-game full-screen toggle.</summary>
        [MenuItem("Tools/Build/WebGL")]
        public static void BuildWebGL() =>
            BuildWebGL(Environment.GetCommandLineArgs().Contains("-fullScreenToggle"));

        [MenuItem("Tools/Build/WebGL (with full-screen toggle)")]
        public static void BuildWebGLWithFullScreenToggle() => BuildWebGL(true);

        static void BuildWebGL(bool fullScreenToggle)
        {
            // gzip with the JavaScript decompression fallback loads from any server (the project's Caddy sends the
            // gzip headers, so browsers decompress natively there). Hashed file names and no IndexedDB data cache keep
            // a returning player from pairing a stale .data with a new .wasm.
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.nameFilesAsHashes = true;
            PlayerSettings.WebGL.dataCaching = false;
            AssetDatabase.SaveAssets();
            Build(BuildTarget.WebGL, "local/build/webgl", BuildOptions.None,
                fullScreenToggle ? new[] { WebFullScreenToggle } : Array.Empty<string>());
        }

        /// <summary>Linux player for scripts/screenshot.sh (Mono, development build so logs are verbose).</summary>
        public static void BuildLinuxForScreenshots() =>
            Build(BuildTarget.StandaloneLinux64, "local/build/linux/Game.x86_64", BuildOptions.Development);

        [MenuItem("Tools/Build/macOS")]
        public static void BuildMacOS() =>
            Build(BuildTarget.StandaloneOSX, $"local/build/macos/{PlayerSettings.productName}.app", BuildOptions.None);

        static void Build(BuildTarget target, string path, BuildOptions options, string[] defines = null)
        {
            string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (scenes.Length == 0)
                throw new InvalidOperationException("No enabled scenes in Build Profiles / EditorBuildSettings.");

            string dir = target == BuildTarget.WebGL ? path : Path.GetDirectoryName(path);
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);

            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = path,
                target = target,
                targetGroup = BuildPipeline.GetBuildTargetGroup(target),
                options = options,
                extraScriptingDefines = defines ?? Array.Empty<string>()
            });
            Debug.Log($"Build {report.summary.result}: {path} ({report.summary.totalErrors} errors, {report.summary.totalTime})");

            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"{target} build {report.summary.result} ({report.summary.totalErrors} errors).");
        }
    }
}
