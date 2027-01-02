using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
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
        static readonly string[] Loose = { "Sky.mat", "Ground.mat", "Haze.mat", "Fire.mat", "Concrete.mat", "Burnt.mat", "Smoke.compute", "Shell.compute", "Shards.compute", "Bits.shader", "Forces.shader", "Photo.shader", "Weave.shader", "Look.asset", "App.asset", "App.uxml", "Guide.md" };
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
            Letters();
            string to = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp")), "look");
            Directory.CreateDirectory(to);
            var bundle = new AssetBundleBuild { assetBundleName = "look.bundle", assetNames = Loose.Select(n => FilmMaker.Home + n).ToArray() };
            if (BuildPipeline.BuildAssetBundles(to, new[] { bundle }, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, BuildTarget.StandaloneWindows64) == null)
                throw new InvalidOperationException("The look of the app didn't build");
            Directory.CreateDirectory(Folder);
            File.Copy(Path.Combine(to, "look.bundle"), Path.Combine(Folder, "look.bundle"), true);
            Debug.Log("NJFLab: the look is built");
        }

        /// <summary>
        /// The font with its letters already drawn. Without this Unity draws them while the window opens, and in some starts that left the whole app
        /// without text. Other letters, like in a name in another script, are still added while it runs.
        /// </summary>
        static void Letters()
        {
            string file = FilmMaker.Home + "Letters.asset";
            if (AssetDatabase.LoadAssetAtPath<FontAsset>(file) != null) return;
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var made = FontAsset.CreateFontAsset(font, 64, 6, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            made.dynamicDataPersistence = DynamicDataPersistence.Persistent; // or the file stays empty
            AssetDatabase.CreateAsset(made, file);
            made.material.name = "Letters";
            AssetDatabase.AddObjectToAsset(made.material, made);
            foreach (var page in made.atlasTextures) { page.name = "Letters"; AssetDatabase.AddObjectToAsset(page, made); }
            string all = new(Enumerable.Range(32, 0x17F - 32).Where(c => c < 127 || c > 160).Select(c => (char)c).Concat("\u2013\u2014\u2018\u2019\u201c\u201d\u2022\u2026\u20ac\u25cf\u25a0\u25cb\u00a0").ToArray());
            made.TryAddCharacters(all, out string missing);
            if (missing?.Length > 0) Debug.Log($"NJFLab: the font has no {missing}");
            foreach (var page in made.atlasTextures) EditorUtility.SetDirty(page);
            EditorUtility.SetDirty(made);
            AssetDatabase.SaveAssets();
        }

        [MenuItem("NJFLab/Build the app")]
        public static void All()
        {
            (PlayerSettings.companyName, PlayerSettings.productName) = ("Porkshop", "Porkshop");
            (PlayerSettings.runInBackground, PlayerSettings.resizableWindow, PlayerSettings.fullScreenMode) = (true, true, FullScreenMode.Windowed);
            (PlayerSettings.defaultScreenWidth, PlayerSettings.defaultScreenHeight) = (1600, 900);
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.bundleVersion = "0.1.5";
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(FilmMaker.Home + "Icon.png");
            var to = UnityEditor.Build.NamedBuildTarget.Standalone;
            PlayerSettings.SetIcons(to, PlayerSettings.GetIconSizes(to, IconKind.Any).Select(_ => icon).ToArray(), IconKind.Any);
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
