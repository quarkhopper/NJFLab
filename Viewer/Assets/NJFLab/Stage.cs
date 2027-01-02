using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace NJFLab.Viewer
{
    /// <summary>Small variations with contrast, see Grit.hlsl. The size is that of the largest ones (m), and with patches some places get more of it than others.</summary>
    [Serializable]
    public struct Grit
    {
        public float strength, size, patches;
        public Grit(float size) => (strength, this.size, patches) = (0, size, 0.5f);
    }

    /// <summary>What can be changed about the picture without calculating the explosion again.</summary>
    [Serializable]
    public sealed class Look
    {
        /// <summary>The temperature that fills the picture (K). Higher is a shorter exposure, and shows folds in a fire that would be all white.</summary>
        public float white = 1350;
        /// <summary>How bright the sky is. It also lights the smoke and the ground.</summary>
        public float sky = 1;
        /// <summary>How bright the sun is. 0 for fires, that bring their own light.</summary>
        public float sun = 0;
        /// <summary>Where the sun is, in degrees: from which side it shines, and how high it stands.</summary>
        public float sunTurn = -75, sunHigh = 35;
        /// <summary>Part of the light that the ground gives back. Soil is 0.15, and pale dry ground about 0.4.</summary>
        public float ground = 0.15f;
        /// <summary>Part of the light that soot gives back. More shows more folds in dark smoke, and makes it grayer.</summary>
        public float gives = 0.2f;
        /// <summary>How far you can see through the haze (m).</summary>
        public float sees = 1500;
        /// <summary>-1 makes the finished picture half as bright.</summary>
        public float exposure = 0;
        /// <summary>How much very bright light scatters in the lens and spills over the whole picture. 0 is only a small glow around the fire.</summary>
        public float glare = 0;
        /// <summary>See Shell.cs for these.</summary>
        public float breading = 0, crisp = 4, crumbs = 8, loose = 2, uneven = 0, bits = 0, fleck = 4;
        public int finer = 2;
        public Grit gritFire = new(0.6f), gritSmoke = new(0.8f), gritDust = new(0.8f), gritFog = new(1.5f);
        public bool Gritty => gritFire.strength + gritSmoke.strength + gritDust.strength + gritFog.strength > 0;
        /// <summary>Layers that can be left out of the picture.</summary>
        public bool dust = true, fog = true, solids = true, detail = true, fire = true;
        /// <summary>How long the shutter is open (ms). Bits get a streak as long as the way they go in that time.</summary>
        public float shutter = 10;

        /// <summary>A fire in the open starts with the look that the owner approved. A ton that comes out of a building needs another exposure.</summary>
        public static Look For(bool walls) => walls ? new Look { white = 1500, sky = 8, ground = 0.4f, sees = 16000 } : new Look();
        /// <summary>Without a fire there's nothing else that gives light.</summary>
        public static Look Daylight => new() { sky = 12, sun = 2, ground = 0.4f, sees = 16000 };
        public Look Copy() => (Look)MemberwiseClone();
        /// <summary>The same look without the fine detail.</summary>
        public Look Plain() { var plain = (Look)MemberwiseClone(); plain.detail = false; return plain; }
        public bool SameShell(Look other) => Gritty == other.Gritty && (detail, breading, crisp, crumbs, loose, uneven, finer, bits, fleck) == (other.detail, other.breading, other.crisp, other.crumbs, other.loose, other.uneven, other.finer, other.bits, other.fleck);
    }

    /// <summary>Where the camera is. It looks at a place above the middle.</summary>
    [Serializable]
    public sealed class View
    {
        /// <summary>In m, along the ground. Aim is how high it looks, and from is how high it is.</summary>
        public float distance = 25, aim = 5, from = 1.7f;
        /// <summary>What's in the middle, if that isn't the bomb (m).</summary>
        public float x = 0, z = 0;
        /// <summary>Around the middle, in radians.</summary>
        public float turn = 0.5f;
        /// <summary>How much the lens sees from top to bottom, in degrees. Large is a wide angle.</summary>
        public float lens = 40;

        public Vector3 Eye => new(x + Mathf.Sin(turn) * distance, from, z - Mathf.Cos(turn) * distance);
        public Vector3 Target => new(x, aim, z);
        /// <summary>How high the horizon is in the picture, from 0 at the bottom to 1 at the top. Changing it only tilts the camera.</summary>
        public float Horizon
        {
            get => 0.5f - (aim - from) / distance / Mathf.Tan(lens / 2 * Mathf.Deg2Rad) / 2;
            set => aim = from + distance * Mathf.Tan(lens / 2 * Mathf.Deg2Rad) * (1 - 2 * value);
        }
        public void Put(Vector3 eye, Vector3 target)
        {
            (x, aim, z, from) = (target.x, target.y, target.z, Mathf.Max(0.2f, eye.y));
            Vector2 away = new(eye.x - target.x, target.z - eye.z);
            if (away.magnitude > 1e-3f) turn = Mathf.Atan2(away.x, away.y);
            distance = Mathf.Max(away.magnitude, 0.5f);
        }
        /// <summary>Moves the camera along with what it looks at, in its own directions (m).</summary>
        public void Fly(Vector3 by)
        {
            Vector3 ahead = (Target - Eye).normalized, right = Vector3.Cross(Vector3.up, ahead).normalized, to = ahead * by.z + right * by.x + Vector3.up * by.y;
            to.y = Mathf.Max(to.y, 0.2f - from);
            Put(Eye + to, Target + to);
        }
        /// <summary>Turns the camera where it is, in radians.</summary>
        public void Turn(float right, float up)
        {
            Vector3 eye = Eye, to = Target - eye;
            float far = to.magnitude, high = Mathf.Clamp(Mathf.Asin(to.y / far) + up, -1.4f, 1.4f), way = Mathf.Atan2(to.x, to.z) + right;
            Put(eye, eye + far * new Vector3(Mathf.Cos(high) * Mathf.Sin(way), Mathf.Sin(high), Mathf.Cos(high) * Mathf.Cos(way)));
        }
        public View Copy() => (View)MemberwiseClone();
    }

    /// <summary>The camera, the sky, the ground and the lights around an explosion. The app and FilmMaker both use it, so they make the same pictures.</summary>
    public sealed class Stage : IDisposable
    {
        public readonly Camera camera;
        public readonly FilmPlayer player;
        readonly GameObject root;
        readonly Material sky, ground, haze, photoGround;
        readonly Vignette corners;
        Photo photo;
        readonly Color paleness;
        readonly Color[] skyColors;
        static readonly string[] SkyColors = { "_Clouds", "_Gaps", "_Horizon" };
        static readonly Color FromSky = new(0.14f, 0.16f, 0.20f);
        readonly ColorAdjustments exposure;
        readonly Bloom glare;
        readonly VolumeProfile adjusts;
        readonly ComputeShader shell;
        readonly Light sun;
        readonly Texture3D dice;
        readonly GameObject floor;
        Look look;

        /// <summary>Random numbers around 0 for the grit, the same ones each time.</summary>
        static Texture3D Dice()
        {
            const int Wide = 64;
            var random = new System.Random(1);
            var values = new ushort[Wide * Wide * Wide];
            for (int n = 0; n < values.Length; n++) values[n] = Mathf.FloatToHalf((float)(Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble())));
            var made = new Texture3D(Wide, Wide, Wide, TextureFormat.RHalf, true) { filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat };
            made.SetPixelData(values, 0);
            made.Apply(true);
            return made;
        }

        /// <param name="asset">Gives a material, shader or so by its file name.</param>
        public Stage(Func<string, Object> asset)
        {
            root = new GameObject("Stage");
            T Part<T>(string name) where T : Component
            {
                var made = new GameObject(name, typeof(T));
                made.transform.SetParent(root.transform, false);
                return made.GetComponent<T>();
            }
            Material Copy(string name) => new((Material)asset(name)); // what's changed here stays here
            (sky, ground, haze) = (Copy("Sky.mat"), Copy("Ground.mat"), Copy("Haze.mat"));
            photoGround = new Material((Shader)asset("Photo.shader"));
            weave = new Material((Shader)asset("Weave.shader"));
            skyColors = Array.ConvertAll(SkyColors, n => sky.GetColor(n).linear);
            paleness = ground.color.linear;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.skybox = sky;
            RenderSettings.reflectionIntensity = 0;

            camera = Part<Camera>("Camera");
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.enabled = false; // it only draws when it's asked to
            var more = camera.GetUniversalAdditionalCameraData();
            (more.renderPostProcessing, more.requiresDepthTexture, more.antialiasing) = (true, true, AntialiasingMode.SubpixelMorphologicalAntiAliasing);

            Transform Shape(PrimitiveType kind, string name, Vector3 size, Material of)
            {
                var made = GameObject.CreatePrimitive(kind);
                (made.name, made.transform.localScale) = (name, size);
                made.transform.SetParent(root.transform, false);
                made.GetComponent<MeshRenderer>().sharedMaterial = of;
                Object.DestroyImmediate(made.GetComponent<Collider>());
                return made.transform;
            }
            floor = Shape(PrimitiveType.Plane, "Ground", Vector3.one * 200, ground).gameObject;
            var air = Shape(PrimitiveType.Cube, "Haze", Vector3.one * 500, haze).GetComponent<MeshRenderer>();
            air.shadowCastingMode = ShadowCastingMode.Off;

            var glow = Part<Light>("Glow");
            glow.type = LightType.Point;
            sun = Part<Light>("Sun");
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;

            player = Part<FilmPlayer>("Film");
            (player.glow, player.haze, player.fire, player.solid, player.smoke) = (glow, air, Copy("Fire.mat"), (Material)asset("Concrete.mat"), (ComputeShader)asset("Smoke.compute"));
            shell = (ComputeShader)asset("Shell.compute");
            player.shardSums = (ComputeShader)asset("Shards.compute");
            player.burnt = (Material)asset("Burnt.mat");
            player.bits = new Material((Shader)asset("Bits.shader"));
            player.flat = new Material((Shader)asset("Forces.shader"));
            player.fire.SetTexture("_Dice", dice = Dice());
            player.Begin();

            Part<Volume>("Look").sharedProfile = (VolumeProfile)asset("Look.asset");
            var above = Part<Volume>("Exposure");
            above.priority = 1;
            above.sharedProfile = adjusts = ScriptableObject.CreateInstance<VolumeProfile>();
            exposure = adjusts.Add<ColorAdjustments>();
            glare = adjusts.Add<Bloom>();
            corners = adjusts.Add<Vignette>();
        }

        /// <summary>Puts a photo behind everything, or takes it away. Set the look after this, because its light comes from the photo too.</summary>
        /// <param name="shape">How wide the film is, compared to how high.</param>
        /// <param name="shows">False while you look from somewhere else than the camera of the film. Then only its light is left.</param>
        public void Behind(Photo to, float shape, bool shows)
        {
            photo = to;
            shows &= to != null;
            Shader.SetGlobalVector("_PhotoShape", new Vector4(to?.Shape ?? 1, shape, shows ? 1 : 0));
            if (to != null) Shader.SetGlobalTexture("_Photo", to.picture);
            floor.GetComponent<MeshRenderer>().sharedMaterial = shows ? photoGround : ground;
            // A photo has dark corners of its own
            if (shows) corners.intensity.Override(0); else corners.intensity.overrideState = false;
        }

        public void Set(View v)
        {
            camera.fieldOfView = v.lens;
            camera.transform.position = v.Eye;
            camera.transform.LookAt(v.Target);
        }

        /// <param name="pure">Only the structure and the forces, in even light and without any effects.</param>
        public void Set(Look to, bool pure = false)
        {
            if (pure) { to = to.Plain(); (to.sky, to.sun, to.exposure, to.glare, to.solids) = (1, 0, 0, 0, true); }
            camera.clearFlags = pure ? CameraClearFlags.SolidColor : CameraClearFlags.Skybox;
            camera.backgroundColor = new Color(0.09f, 0.1f, 0.115f);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = !pure;
            floor.SetActive(!pure);
            player.Pure = pure;
            bool shellChanged = look == null || !look.SameShell(to);
            look = to.Copy();
            player.fire.SetFloat("_WhiteHot", to.white);
            player.fire.SetFloat("_Gives", to.gives);
            haze.SetFloat("_Sees", to.sees);
            for (int n = 0; n < SkyColors.Length; n++) sky.SetColor(SkyColors[n], ((photo == null ? skyColors[n] : n == 2 ? photo.level : photo.above) * to.sky).gamma);
            Color around = (photo?.around ?? FromSky.linear) * to.sky;
            RenderSettings.ambientLight = pure ? Color.white : around.gamma;
            photoGround.SetVector("_PhotoLight", around);
            (sun.enabled, sun.intensity) = (to.sun > 0, to.sun);
            sun.transform.rotation = Quaternion.Euler(to.sunHigh, to.sunTurn, 0);
            ground.color = (paleness * (to.ground / 0.15f)).gamma;
            exposure.postExposure.Override(to.exposure);
            // At 0 it's the glow of Look.asset. More also spreads it further, up to all of the picture
            glare.intensity.Override(0.35f + to.glare);
            glare.scatter.Override(Mathf.Lerp(0.7f, 0.95f, to.glare * 4));
            glare.maxIterations.Override(to.glare > 0 ? 8 : 6);
            if (shellChanged) player.SetShell(to.detail && (to.breading > 0 || to.bits > 0 || to.Gritty) ? new Shell(shell, to.breading, to.crisp, to.crumbs, to.loose, to.finer, to.uneven, to.bits, to.fleck / 100, to.Gritty) : null);
            Vector4 Each(Func<Grit, float> what) => new(what(to.gritFire), what(to.gritSmoke), what(to.gritDust), what(to.gritFog));
            player.fire.SetVector("_GritStrong", Each(g => g.strength));
            player.fire.SetVector("_GritSize", Each(g => Mathf.Max(g.size, 0.02f)));
            player.fire.SetVector("_GritPatches", Each(g => g.patches));
            player.bits.SetFloat("_Shutter", to.shutter / 1000);
            (player.showDust, player.showFog, player.showSolids, player.showFire) = (to.dust, to.fog, to.solids, to.fire);
            player.Relight();
        }

        readonly Material weave;
        const int OnePass = 1200; // how many pixels high a drawing may get. A 4K picture in one go can keep the card busy for so long that Windows stops it

        /// <summary>Draws the picture. A large one takes several drawings that are a part of a pixel apart, woven together. That costs time and no memory.</summary>
        public void Draw(RenderTexture to)
        {
            int passes = Mathf.CeilToInt(Mathf.Min(to.width, to.height) / (float)OnePass);
            if (to.width % passes + to.height % passes > 0) passes = 1;
            Shader.SetGlobalVector(Pass, new Vector4(0, 0, passes));
            if (passes == 1)
            {
                camera.targetTexture = to;
                camera.Render();
                camera.targetTexture = null;
                return;
            }
            var more = camera.GetUniversalAdditionalCameraData();
            var smooths = more.antialiasing;
            more.antialiasing = AntialiasingMode.None; // it would look for edges in every second pixel
            var one = RenderTexture.GetTemporary(to.width / passes, to.height / passes, 24, to.format, RenderTextureReadWrite.sRGB);
            camera.targetTexture = one;
            camera.ResetProjectionMatrix();
            var plain = camera.projectionMatrix;
            for (int n = 0; n < passes * passes; n++)
            {
                var part = new Vector4(n % passes, n / passes, passes);
                var moved = plain;
                moved.m02 += 2 * ((part.x + 0.5f) / passes - 0.5f) / one.width;
                moved.m12 += 2 * ((part.y + 0.5f) / passes - 0.5f) / one.height;
                camera.projectionMatrix = moved;
                Shader.SetGlobalVector(Pass, part);
                camera.Render();
                Graphics.Blit(one, to, weave);
            }
            camera.ResetProjectionMatrix();
            camera.targetTexture = null;
            more.antialiasing = smooths;
            RenderTexture.ReleaseTemporary(one);
            Shader.SetGlobalVector(Pass, new Vector4(0, 0, 1));
        }
        static readonly int Pass = Shader.PropertyToID("_Pass");

        public void Dispose()
        {
            player.SetShell(null);
            Object.DestroyImmediate(root);
            foreach (Object made in new Object[] { sky, ground, haze, photoGround, weave, adjusts, dice }) Object.DestroyImmediate(made);
        }
    }
}
