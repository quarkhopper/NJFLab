using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>
    /// What burned walls look like: brown where it starts, then black, and red where it still glows. Two strips of color that the corners of the shards point
    /// in to, so the walls keep their own material and light. How hot and how far it burned comes from the simulation.
    /// </summary>
    public static class Scorch
    {
        const int Steps = 256;
        const float Hottest = 1800, Black = 0.05f; // K, and how much gas (kg/m2) came off when it's black. An assumption: about 0.15 mm of wood
        static Texture2D chars, glows;
        static float white, strong;

        /// <param name="place">Where that corner was at the start. Wood doesn't char evenly, so that makes it a bit patchy.</param>
        public static Vector2 At(Vector3 place, float hot, float gone)
        {
            float patch = Mathf.PerlinNoise(3 * place.x + 2 * place.y + 100, 3 * place.z + 2.5f * place.y + 100);
            return new Vector2(Mathf.Clamp01(gone / Black * (0.5f + patch)), Mathf.Clamp01(hot / Hottest));
        }

        /// <summary>Gives a material the strips.</summary>
        public static void Put(Material to)
        {
            if (chars == null)
            {
                chars = new Texture2D(Steps, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Char" };
                Color brown = new(0.45f, 0.3f, 0.2f), black = new(0.12f, 0.11f, 0.1f); // of the color that was there. Char itself gives back about 3% of the light
                for (int n = 0; n < Steps; n++)
                {
                    float x = n / (Steps - 1f);
                    chars.SetPixel(n, 0, x < 0.3f ? Color.Lerp(Color.white, brown, x / 0.3f) : Color.Lerp(brown, black, (x - 0.3f) / 0.5f));
                }
                chars.Apply(false);
                glows = new Texture2D(1, Steps, TextureFormat.RGBAHalf, false, true) { wrapMode = TextureWrapMode.Clamp, name = "Embers" };
                white = 0;
                Glow(1350, 1);
            }
            to.SetTexture("_BaseMap", chars);
            to.SetTexture("_EmissionMap", glows);
        }

        /// <summary>The same glow as the fire (GlowOf in Smoke.hlsl), at the same exposure.</summary>
        public static void Glow(float whiteHot, float exposure)
        {
            if (glows == null || white == whiteHot && strong == exposure) return;
            (white, strong) = (whiteHot, exposure);
            const float C = 14388;
            float[] waves = { 0.61f, 0.55f, 0.465f };
            for (int n = 0; n < Steps; n++)
            {
                float hot = Mathf.Max(300, n / (Steps - 1f) * Hottest);
                float Of(float wave) => exposure * 0.88f * (Mathf.Exp(C / (waves[0] * whiteHot)) - 1) / (Mathf.Exp(Mathf.Min(C / (wave * hot), 80)) - 1) * Mathf.Pow(waves[0] / wave, 5);
                glows.SetPixel(0, n, new Color(Of(waves[0]), Of(waves[1]), Of(waves[2])));
            }
            glows.Apply(false);
        }
    }
}
