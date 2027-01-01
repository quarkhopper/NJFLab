using System;
using System.IO;
using UnityEditor;
using UnityEditor.Media;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Makes the scene that plays a run, and pictures of it. From the command line:
    /// Unity -batchmode -quit -projectPath Viewer -executeMethod NJFLab.Viewer.FilmMaker.Render -frames [folder] -out [folder]
    /// and if you want -every 2 -width 1280 -height 720 -distance 25 -aim 5 -turn 0.5 -sees 1500 (how far you can see through the haze, in m) -exposure 0 (-1 makes the finished picture half as bright)
    /// -white 1350 (the temperature that fills the picture, in K. Higher is a shorter exposure, and shows folds in a fire that would be all white)
    /// -gives 0.2 (the part of the light that soot gives back. More shows more of the folds in dark smoke, and makes it grayer)
    /// -sky 1 (how bright the sky is. It also lights the smoke and the ground)
    /// -from 1.7 (how high the camera is, in m) and -ground 0.15 (the part of the light that the ground gives back. That's soil, and pale dry ground gives about 0.4)
    /// -breading 1 (which part of the edge gets fine folds, the most violent places first. 0 is off, the standard, 0.1 only the most violent, and 1 everywhere), with
    /// -crisp 6 (how strong), -crumbs 8 (the widest folds, in cells), -loose 2 (how far they can push the surface) and -finer 2 (cells in one of the simulation). See Shell.cs
    /// -only 9,30,60 (only these frames)
    /// It makes a film.mp4, a film.html that plays in a browser, and a picture of each frame. The width and height have to be even.
    /// </summary>
    public static class FilmMaker
    {
        const string Home = "Assets/NJFLab/", SceneFile = Home + "Film.unity";

        [MenuItem("NJFLab/Play the frames of a run...")]
        static void Choose()
        {
            string folder = EditorUtility.OpenFolderPanel("A folder with .njf files", Path.GetFullPath(Path.Combine(Application.dataPath, "../../Runs")), "");
            if (folder == "" || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Build(folder, 25, 5, 0.5f);
            EditorApplication.EnterPlaymode();
        }

        public static void Render()
        {
            int width = (int)Number("width", 1280), height = (int)Number("height", 720), every = (int)Number("every", 1);
            string to = Argument("out") ?? throw new ArgumentException("Where do the pictures go? -out [folder]");
            var (player, camera) = Build(Argument("frames") ?? throw new ArgumentException("Which frames? -frames [folder]"), Number("distance", 25), Number("aim", 5), Number("turn", 0.5f));
            Directory.CreateDirectory(to);
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var picture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            camera.targetTexture = target;
            // Only for this film, and not in the material that's kept
            player.haze.sharedMaterial = new Material(player.haze.sharedMaterial);
            player.haze.sharedMaterial.SetFloat("_Sees", Number("sees", player.haze.sharedMaterial.GetFloat("_Sees")));
            player.fire = new Material(player.fire);
            player.fire.SetFloat("_WhiteHot", Number("white", player.fire.GetFloat("_WhiteHot")));
            player.fire.SetFloat("_Gives", Number("gives", player.fire.GetFloat("_Gives")));
            if (Number("sky", 1) is var bright && bright != 1)
            {
                var sky = RenderSettings.skybox = new Material(RenderSettings.skybox);
                foreach (string name in new[] { "_Clouds", "_Gaps", "_Horizon" }) sky.SetColor(name, (sky.GetColor(name).linear * bright).gamma);
                RenderSettings.ambientLight = (RenderSettings.ambientLight.linear * bright).gamma;
            }
            if (Number("ground", 0.15f) is var pale && pale != 0.15f)
            {
                var ground = GameObject.Find("Ground").GetComponent<MeshRenderer>();
                ground.sharedMaterial = new Material(ground.sharedMaterial);
                ground.sharedMaterial.color = (ground.sharedMaterial.color.linear * (pale / 0.15f)).gamma;
            }
            if (Number("exposure", 0) != 0)
            {
                var darker = new GameObject("Exposure", typeof(Volume)).GetComponent<Volume>();
                darker.priority = 1;
                darker.profile = ScriptableObject.CreateInstance<VolumeProfile>();
                darker.profile.Add<ColorAdjustments>().postExposure.Override(Number("exposure", 0));
            }
            player.Open(player.folder);
            if (Number("breading", 0) > 0) player.shell = new Shell(AssetDatabase.LoadAssetAtPath<ComputeShader>(Home + "Shell.compute"), Number("breading", 0), Number("crisp", 6), Number("crumbs", 8), Number("loose", 2), (int)Number("finer", 2));

            var only = Argument("only")?.Split(',');
            var all = new System.Collections.Generic.List<string>();
            // At the speed of the real thing. Loose frames don't make a video
            using var video = only != null || player.Length <= 0 ? null : new MediaEncoder(Path.Combine(to, "film.mp4"), new VideoTrackAttributes
            {
                frameRate = new MediaRational(Mathf.Max(1, (int)Math.Round((player.Count - 1) / player.Length / every))),
                width = (uint)width, height = (uint)height, includeAlpha = false, bitRateMode = VideoBitrateMode.High
            });
            for (int n = 0; n < player.Count; n++)
            {
                if (only != null ? Array.IndexOf(only, n.ToString()) < 0 : n % every > 0) { player.Skip(n); continue; }
                player.Show(n);
                camera.Render();
                RenderTexture.active = target;
                picture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                picture.Apply(false);
                video?.AddFrame(picture);
                byte[] jpg = picture.EncodeToJPG(92);
                File.WriteAllBytes(Path.Combine(to, $"{all.Count:00000}.jpg"), jpg);
                all.Add($"\"{Convert.ToBase64String(jpg)}\"");
            }
            File.WriteAllText(Path.Combine(to, "film.html"), Page.Replace("PICTURES", string.Join(",", all)).Replace("SECONDS", player.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            player.shell?.Dispose();
            Debug.Log($"NJFLab: {all.Count} pictures in {to}");
        }

        /// <summary>Plays the pictures in a browser, until there are real videos.</summary>
        const string Page = @"<!DOCTYPE html><html lang=""en""><meta charset=""utf-8""><title>Film</title>
<style>html,body{margin:0;height:100%;background:#000;color:#aaa;font:14px system-ui}body{display:flex;flex-direction:column}img{flex:1;min-height:0;object-fit:contain}
div{display:flex;gap:12px;padding:10px;align-items:center}input{flex:1}button,select{background:#222;color:#ddd;border:0;border-radius:4px;padding:6px 12px}</style>
<img id=""i"" alt=""The film""><div><button id=""p"">Pause</button><input id=""t"" type=""range"" min=""0"" step=""1"" value=""0"" aria-label=""Time""><span id=""s""></span>
<select id=""v"" aria-label=""Speed""><option value=""1"">As fast as real</option><option value=""0.5"" selected>Half speed</option><option value=""0.2"">Slow motion</option><option value=""0.05"">20 times slower</option></select></div>
<script>const all=[PICTURES].map(d=>{const i=new Image();i.src='data:image/jpeg;base64,'+d;return i.src}),long=SECONDS,$=n=>document.getElementById(n);
if(long<1)$('v').value='0.05';let now=0,last=0,play=true;$('t').max=all.length-1;$('p').onclick=()=>{play=!play;$('p').textContent=play?'Pause':'Play'};
$('t').oninput=()=>{now=$('t').value/(all.length-1)*long;if(play)$('p').click()};
function step(ms){if(play)now=(now+(ms-last)/1000*$('v').value)%long;last=ms;const n=Math.round(now/long*(all.length-1));
if($('i').src!==all[n])$('i').src=all[n];$('t').value=n;$('s').textContent=now.toFixed(2)+' s';requestAnimationFrame(step)}requestAnimationFrame(step)</script></html>";

        static (FilmPlayer, Camera) Build(string folder, float distance, float aim, float turn)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.14f, 0.16f, 0.20f) /* what the sky gives */;
            RenderSettings.skybox = Asset("Sky.mat", () => new Material(Shader.Find("NJFLab/Sky")));
            RenderSettings.reflectionIntensity = 0;

            var camera = new GameObject("Camera", typeof(Camera), typeof(AudioListener)) { tag = "MainCamera" }.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.fieldOfView = 40;
            camera.transform.position = new Vector3(Mathf.Sin(turn) * distance, Number("from", 1.7f), -Mathf.Cos(turn) * distance);
            camera.transform.LookAt(new Vector3(0, aim, 0));
            var more = camera.GetUniversalAdditionalCameraData();
            (more.renderPostProcessing, more.requiresDepthTexture) = (true, true);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = Vector3.one * 200;
            ground.GetComponent<MeshRenderer>().sharedMaterial = Asset("Ground.mat", () =>
            {
                var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.43f, 0.41f, 0.38f) /* gives back 15% of the light, like soil */ };
                m.SetFloat("_Smoothness", 0.25f);
                return m;
            });

            var glow = new GameObject("Glow", typeof(Light)).GetComponent<Light>();
            glow.type = LightType.Point;
            var player = new GameObject("Film", typeof(FilmPlayer)).GetComponent<FilmPlayer>();
            (player.folder, player.glow) = (folder, glow);
            var haze = GameObject.CreatePrimitive(PrimitiveType.Cube);
            haze.name = "Haze";
            haze.transform.localScale = Vector3.one * 500;
            UnityEngine.Object.DestroyImmediate(haze.GetComponent<Collider>());
            player.haze = haze.GetComponent<MeshRenderer>();
            player.haze.sharedMaterial = Asset("Haze.mat", () => new Material(Shader.Find("NJFLab/Haze")));
            player.haze.shadowCastingMode = ShadowCastingMode.Off;
            player.solid = Asset("Concrete.mat", () =>
            {
                var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.6f, 0.58f, 0.55f) };
                m.SetFloat("_Smoothness", 0.15f);
                return m;
            });
            player.fire = Asset("Fire.mat", () => new Material(Shader.Find("NJFLab/Fire")));
            player.smoke = AssetDatabase.LoadAssetAtPath<ComputeShader>(Home + "Smoke.compute");

            var look = new GameObject("Look", typeof(Volume)).GetComponent<Volume>();
            look.sharedProfile = Asset("Look.asset", () => ScriptableObject.CreateInstance<VolumeProfile>());
            if (look.sharedProfile.components.Count == 0)
            {
                Add<Tonemapping>(t => t.mode.Override(TonemappingMode.ACES));
                Add<Bloom>(b => { b.intensity.Override(0.35f); b.threshold.Override(1); b.scatter.Override(0.7f); });
                Add<Vignette>(v => v.intensity.Override(0.25f));
                AssetDatabase.SaveAssets();
            }
            EditorSceneManager.SaveScene(scene, SceneFile);
            return (player, camera);

            void Add<T>(Action<T> set) where T : VolumeComponent
            {
                var part = look.sharedProfile.Add<T>();
                set(part);
                AssetDatabase.AddObjectToAsset(part, look.sharedProfile);
            }
        }

        /// <summary>Made once, so what's changed in the editor stays like that.</summary>
        static T Asset<T>(string name, Func<T> make) where T : UnityEngine.Object
        {
            var found = AssetDatabase.LoadAssetAtPath<T>(Home + name);
            if (found != null) return found;
            AssetDatabase.CreateAsset(make(), Home + name);
            return AssetDatabase.LoadAssetAtPath<T>(Home + name);
        }

        static string Argument(string name)
        {
            string[] all = Environment.GetCommandLineArgs();
            int n = Array.IndexOf(all, "-" + name);
            return n >= 0 && n + 1 < all.Length ? all[n + 1] : null;
        }

        static float Number(string name, float normally) =>
            Argument(name) is { } text ? float.Parse(text, System.Globalization.CultureInfo.InvariantCulture) : normally;
    }
}
