using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Makes films from the command line, without the app:
    /// Unity -batchmode -quit -projectPath Viewer -executeMethod NJFLab.Viewer.FilmMaker.Render -frames [folder] -out [folder]
    /// and if you want -every 2 -width 1280 -height 720 -distance 25 -aim 5 -turn 0.5 -sees 1500 (how far you can see through the haze, in m) -exposure 0 (-1 makes the finished picture half as bright) -glare 0 (how much bright light spills over the picture)
    /// -white 1350 (the temperature that fills the picture, in K. Higher is a shorter exposure, and shows folds in a fire that would be all white)
    /// -gives 0.2 (the part of the light that soot gives back. More shows more of the folds in dark smoke, and makes it grayer)
    /// -sky 1 (how bright the sky is. It also lights the smoke and the ground)
    /// -sun 0 (how bright the sun is, for walls without a fire) and -x 0 -z 0 (what the camera looks at, if that isn't the bomb)
    /// -from 1.7 (how high the camera is, in m) and -ground 0.15 (the part of the light that the ground gives back. That's soil, and pale dry ground gives about 0.4)
    /// -breading 1 (which part of the edge gets fine folds, the most violent places first. 0 is off, the standard, 0.1 only the most violent, and 1 everywhere), with
    /// -crisp 4 (how strong), -crumbs 8 (the widest folds, in cells), -loose 2 (how far they can push the surface), -uneven 0 (more energy in some places and less in others) and -finer 2 (cells in one of the simulation). See Shell.cs
    /// -bits 0 (flecks that fly along, for each m3 of the edge), -fleck 4 (how wide the smallest are, in cm) and -shutter 10 (how long their streaks are, in ms)
    /// -only 9,30,60 (only these frames) and -pure 1 (only the structure and the forces, like the Simulation tab)
    /// It makes a film.mp4, a film.html that plays in a browser, and a picture of each frame. The width and height have to be even.
    /// </summary>
    public static class FilmMaker
    {
        public const string Home = "Assets/NJFLab/";

        public static void Render()
        {
            int width = (int)Number("width", 1280), height = (int)Number("height", 720), every = (int)Number("every", 1);
            string to = Argument("out") ?? throw new ArgumentException("Where do the pictures go? -out [folder]");
            string frames = Argument("frames") ?? throw new ArgumentException("Which frames? -frames [folder]");

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            using var stage = new Stage(name => AssetDatabase.LoadMainAssetAtPath(Home + name));
            var (player, normal) = (stage.player, new Look());
            // -photo is a picture behind it, -horizon where its horizon is (0 to 1, from the bottom), and -sunTurn and -sunHigh where its sun is
            using var photo = Argument("photo") is { } behind ? new Photo(behind, AssetDatabase.LoadAssetAtPath<Shader>(Home + "Photo.shader")) : null;
            stage.Behind(photo, (float)width / height, true);
            var view = new View { distance = Number("distance", 25), aim = Number("aim", 5), from = Number("from", 1.7f), turn = Number("turn", 0.5f), x = Number("x", 0), z = Number("z", 0), lens = Number("lens", photo?.lens > 0 ? photo.lens : 40) };
            if (Argument("horizon") != null) view.Horizon = Number("horizon", 0.5f);
            stage.Set(view);
            stage.Set(new Look
            {
                white = Number("white", normal.white), sky = Number("sky", normal.sky), sun = Number("sun", normal.sun), sunTurn = Number("sunTurn", normal.sunTurn), sunHigh = Number("sunHigh", normal.sunHigh), ground = Number("ground", normal.ground), gives = Number("gives", normal.gives),
                sees = Number("sees", normal.sees), exposure = Number("exposure", normal.exposure), glare = Number("glare", normal.glare), breading = Number("breading", normal.breading), crisp = Number("crisp", normal.crisp),
                crumbs = Number("crumbs", normal.crumbs), loose = Number("loose", normal.loose), uneven = Number("uneven", normal.uneven), finer = (int)Number("finer", normal.finer),
                bits = Number("bits", normal.bits), fleck = Number("fleck", normal.fleck), shutter = Number("shutter", normal.shutter), gritFire = Gritty("Fire", normal.gritFire), gritSmoke = Gritty("Smoke", normal.gritSmoke), gritDust = Gritty("Dust", normal.gritDust), gritFog = Gritty("Fog", normal.gritFog),
            }, Number("pure", 0) > 0);
            // The models that it was made with
            if (File.Exists(Path.Combine(frames, "things.json")))
                player.SetModels(JsonUtility.FromJson<Project>(File.ReadAllText(Path.Combine(frames, "things.json"))).things.Where(t => t.IsModel)
                    .Select(t => (t, ModelFile.Load(Path.Combine(Argument("models") ?? Path.Combine(frames, "..", "models"), t.model)))).Where(m => m.Item2 != null).ToList());
            Directory.CreateDirectory(to);
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var picture = new Texture2D(width, height, TextureFormat.BGRA32, false);
            stage.camera.targetTexture = target;
            player.Open(frames);
            var only = Argument("only")?.Split(',');
            var all = new System.Collections.Generic.List<string>();
            // At the speed of the real thing. Loose frames don't make a video
            using (var video = only != null || player.Length <= 0 ? null : new Mp4(Path.Combine(to, "film.mp4"), width, height, Math.Max(1, (int)Math.Round((player.Count - 1) / player.Length / every))))
                for (int n = 0; n < player.Count; n++)
                {
                    if (only != null ? Array.IndexOf(only, n.ToString()) < 0 : n % every > 0) { player.Skip(n); continue; }
                    player.Show(n);
                    if (all.Count == 0) stage.camera.Render(); // new materials only get their colors after the first time
                    stage.camera.Render();
                    RenderTexture.active = target;
                    picture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    video?.Add(picture);
                    byte[] jpg = picture.EncodeToJPG(92);
                    File.WriteAllBytes(Path.Combine(to, $"{all.Count:00000}.jpg"), jpg);
                    all.Add($"\"{Convert.ToBase64String(jpg)}\"");
                }
            File.WriteAllText(Path.Combine(to, "film.html"), Page.Replace("PICTURES", string.Join(",", all)).Replace("SECONDS", player.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)));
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

        static string Argument(string name)
        {
            string[] all = Environment.GetCommandLineArgs();
            int n = Array.IndexOf(all, "-" + name);
            return n >= 0 && n + 1 < all.Length ? all[n + 1] : null;
        }

        /// <summary>-gritDust 1 (how strong), -gritDustSize 0.8 (m) and -gritDustPatches 0.5, and the same for Fire, Smoke and Fog.</summary>
        static Grit Gritty(string of, Grit normal) => new() { strength = Number("grit" + of, 0), size = Number("grit" + of + "Size", normal.size), patches = Number("grit" + of + "Patches", normal.patches) };

        static float Number(string name, float normally) =>
            Argument(name) is { } text ? float.Parse(text, System.Globalization.CultureInfo.InvariantCulture) : normally;
    }
}
