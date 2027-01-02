using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Builds the app in Viewer/Build, from the command line:
    /// Unity -batchmode -quit -projectPath Viewer -executeMethod NJFLab.Viewer.AppMaker.All
    /// With AppMaker.Look it only makes the file with the shaders, materials and the layout. That also works while the app
    /// is open, and it shows after POST /refresh.
    /// </summary>
    public static class AppMaker
    {
        static readonly string[] Loose = { "Sky.mat", "Ground.mat", "Haze.mat", "Fire.mat", "Concrete.mat", "Smoke.compute", "Shell.compute", "Bits.shader", "Look.asset", "App.asset", "App.uxml", "Guide.md" };
        static string Folder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Build"));

        [MenuItem("NJFLab/Build the look of the app")]
        public static void Look()
        {
            string panel = FilmMaker.Home + "App.asset";
            if (AssetDatabase.LoadAssetAtPath<PanelSettings>(panel) == null)
            {
                var made = ScriptableObject.CreateInstance<PanelSettings>();
                made.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(FilmMaker.Home + "App.tss");
                AssetDatabase.CreateAsset(made, panel);
                AssetDatabase.SaveAssets();
            }
            string to = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp")), "look");
            Directory.CreateDirectory(to);
            var bundle = new AssetBundleBuild { assetBundleName = "look.bundle", assetNames = Loose.Select(n => FilmMaker.Home + n).ToArray() };
            if (BuildPipeline.BuildAssetBundles(to, new[] { bundle }, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, BuildTarget.StandaloneWindows64) == null)
                throw new InvalidOperationException("The look of the app didn't build");
            Directory.CreateDirectory(Folder);
            File.Copy(Path.Combine(to, "look.bundle"), Path.Combine(Folder, "look.bundle"), true);
            Debug.Log("NJFLab: the look is built");
        }

        [MenuItem("NJFLab/Build the app")]
        public static void All()
        {
            (PlayerSettings.companyName, PlayerSettings.productName) = ("Porkshop", "Porkshop");
            (PlayerSettings.runInBackground, PlayerSettings.resizableWindow, PlayerSettings.fullScreenMode) = (true, true, FullScreenMode.Windowed);
            (PlayerSettings.defaultScreenWidth, PlayerSettings.defaultScreenHeight) = (1600, 900);
            PlayerSettings.SplashScreen.show = false;
            string scene = FilmMaker.Home + "App.unity";
            var made = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("App", typeof(App));
            EditorSceneManager.SaveScene(made, scene);
            var built = BuildPipeline.BuildPlayer(new[] { scene }, Path.Combine(Folder, "NJFLab.exe"), BuildTarget.StandaloneWindows64, BuildOptions.None);
            if (built.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("The app didn't build");
            Look();
            Debug.Log("NJFLab: the app is built");
        }
    }
}
