using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace StrayRat.EditorTools
{
    /// <summary>
    /// 打包一个 macOS 独立可执行文件。
    ///
    /// 为什么要打包：同一个 Unity 工程不能被打开两次，所以「三个人」在本机测试时，
    /// 只能是「编辑器当房主 + 两个应用实例当客户端」，或者干脆三个应用实例。
    ///
    /// 命令行：
    ///   Tuanjie -batchmode -quit -projectPath . -executeMethod StrayRat.EditorTools.SRBuildApp.BuildMac
    /// 菜单：
    ///   Stray Rat → Build Mac App (multiplayer)
    /// </summary>
    public static class SRBuildApp
    {
        private const string ScenePath = "Assets/Scenes/StrayRat.unity";
        private const string OutPath = "Build/StrayRat.app";

        [MenuItem("Stray Rat/Build Mac App (multiplayer)")]
        public static void BuildMac()
        {
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = OutPath,
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary s = report.summary;

            Debug.Log("[SRBUILD] result=" + s.result
                      + " size=" + (s.totalSize / (1024 * 1024)) + "MB"
                      + " errors=" + s.totalErrors
                      + " warnings=" + s.totalWarnings
                      + " time=" + s.totalTime.TotalSeconds.ToString("F0") + "s"
                      + " out=" + OutPath);

            if (s.result != BuildResult.Succeeded)
            {
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// 打包网页版（WebGL），输出到 Build/Web。
        ///
        /// 命令行：
        ///   Tuanjie -batchmode -quit -projectPath . -executeMethod StrayRat.EditorTools.SRBuildApp.BuildWebGL
        ///
        /// 压缩关掉：本地用 python -m http.server 直接就能跑，部署时再交给平台做 gzip/brotli。
        /// </summary>
        [MenuItem("Stray Rat/Build Web (WebGL)")]
        public static void BuildWebGL()
        {
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.linkerTarget = WebGLLinkerTarget.Wasm;
            PlayerSettings.runInBackground = true;
            // 铺满窗口的网页模板（Assets/WebGLTemplates/StrayRat）：web/server.js 的 /play 页把它放进 iframe。
            PlayerSettings.WebGL.template = "PROJECT:StrayRat";

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = "Build/Web",
                target = BuildTarget.WebGL,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary s = report.summary;

            Debug.Log("[SRBUILD] WebGL result=" + s.result
                      + " size=" + (s.totalSize / (1024 * 1024)) + "MB"
                      + " errors=" + s.totalErrors
                      + " warnings=" + s.totalWarnings
                      + " time=" + s.totalTime.TotalSeconds.ToString("F0") + "s");

            if (s.result != BuildResult.Succeeded)
            {
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
            else if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }
    }
}
