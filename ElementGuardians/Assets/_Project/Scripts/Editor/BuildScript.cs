using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace EG.EditorTools
{
    /// Batchmode entry points: -executeMethod EG.EditorTools.BuildScript.BuildServer|BuildRelease|BuildClientDev|BuildDev|BuildAll
    public static class BuildScript
    {
        public const string BootScene = "Assets/_Project/Scenes/Boot.unity";
        /// The biome scenes a client loads for a level's look; the server only reads the baked maps.
        static readonly string[] LevelScenes = { "Assets/_Project/Scenes/Biome_Highland.unity", "Assets/_Project/Scenes/Biome_Forest.unity", "Assets/_Project/Scenes/Biome_Desert.unity", "Assets/_Project/Scenes/Biome_Tundra.unity", "Assets/_Project/Scenes/Biome_Volcano.unity" };
        const string Root = "../Build/";

        public static void BuildServer() => Exit(Build(StandaloneBuildSubtarget.Server, Root + "Server/ElementGuardiansServer.exe", development: true));
        /// The one exe that ships (SPEC-v3 §3.1): the game, and with -server its own headless server.
        public const string ReleaseExe = Root + "Release/ElementGuardians/ElementGuardians.exe";

        public static void BuildRelease() => Exit(Build(StandaloneBuildSubtarget.Player, ReleaseExe, development: false));
        public static void BuildClientDev() => Exit(Build(StandaloneBuildSubtarget.Player, Root + "ClientDev/ElementGuardians.exe", development: true));

        public static void BuildDev() => Exit(
            Build(StandaloneBuildSubtarget.Server, Root + "Server/ElementGuardiansServer.exe", true)
            && Build(StandaloneBuildSubtarget.Player, Root + "ClientDev/ElementGuardians.exe", true));

        public static void BuildAll() => Exit(
            Build(StandaloneBuildSubtarget.Server, Root + "Server/ElementGuardiansServer.exe", true)
            && Build(StandaloneBuildSubtarget.Player, Root + "ClientDev/ElementGuardians.exe", true)
            && Build(StandaloneBuildSubtarget.Player, ReleaseExe, false));

        static bool Build(StandaloneBuildSubtarget subtarget, string path, bool development)
        {
            var options = new BuildPlayerOptions
            {
                scenes = subtarget == StandaloneBuildSubtarget.Server ? new[] { BootScene } : new[] { BootScene }.Concat(LevelScenes).ToArray(),
                locationPathName = path,
                target = BuildTarget.StandaloneWindows64,
                subtarget = (int)subtarget,
                options = development ? BuildOptions.Development : BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            // Building the server switches the editor to the server subtarget (UNITY_SERVER), which would
            // exclude EG.Client from editor compilation. Always return to the player subtarget.
            EditorUserBuildSettings.standaloneBuildSubtarget = StandaloneBuildSubtarget.Player;
            Debug.Log($"EG_BUILD {subtarget} dev={development} -> {path}: {report.summary.result}, {report.summary.totalSize / (1024 * 1024)} MB, errors={report.summary.totalErrors}");
            return report.summary.result == BuildResult.Succeeded;
        }

        static void Exit(bool ok)
        {
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
