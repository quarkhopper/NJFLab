using System;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NJFLab.Viewer
{
    /// <summary>A photo that goes behind the explosion, and the light in it.</summary>
    public sealed class Photo : IDisposable
    {
        public const string Kinds = "jpg;*.jpeg;*.png";
        const int Most = 3840, Few = 32;

        /// <summary>The photo, as bright as it has to be to come out of the camera the same.</summary>
        public readonly RenderTexture picture;
        public float Shape => (float)picture.width / picture.height;
        /// <summary>The light from above, from the horizon and from all around.</summary>
        public readonly Color above, level, around;
        /// <summary>What the lens saw from top to bottom, in degrees. 0 if the file doesn't say.</summary>
        public readonly float lens;

        public Photo(string file, Shader shader)
        {
            byte[] bytes = File.ReadAllBytes(file);
            var saved = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            var undo = new Material(shader);
            try
            {
                if (!saved.LoadImage(bytes, false)) throw new InvalidDataException("This picture can't be read. Use a JPG or PNG");
                var (way, millimeters) = Notes(bytes);
                bool turned = way >= 5;
                float wide = turned ? saved.height : saved.width, high = turned ? saved.width : saved.height, less = Mathf.Min(1, Most / Mathf.Max(wide, high));
                picture = new RenderTexture((int)(wide * less) / 2 * 2, (int)(high * less) / 2 * 2, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { useMipMap = true, wrapMode = TextureWrapMode.Clamp };
                var (across, up) = way switch
                {
                    2 => (new Vector2(-1, 0), new Vector2(0, 1)), 3 => (new Vector2(-1, 0), new Vector2(0, -1)), 4 => (new Vector2(1, 0), new Vector2(0, -1)),
                    5 => (new Vector2(0, -1), new Vector2(-1, 0)), 6 => (new Vector2(0, 1), new Vector2(-1, 0)), 7 => (new Vector2(0, 1), new Vector2(1, 0)), 8 => (new Vector2(0, -1), new Vector2(1, 0)),
                    _ => (new Vector2(1, 0), new Vector2(0, 1)),
                };
                undo.SetVector("_Across", across);
                undo.SetVector("_Up", up);
                Graphics.Blit(saved, picture, undo, undo.FindPass("Undo"));
                // The 35 mm that it's compared with is 43.3 mm from corner to corner
                if (millimeters > 0) lens = 2 * Mathf.Atan(43.27f * high / Mathf.Sqrt(wide * wide + high * high) / 2 / millimeters) * Mathf.Rad2Deg;

                var small = RenderTexture.GetTemporary(Few, Few, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                Graphics.Blit(picture, small);
                var read = new Texture2D(Few, Few, TextureFormat.RGBAFloat, false, true);
                var was = RenderTexture.active;
                RenderTexture.active = small;
                read.ReadPixels(new Rect(0, 0, Few, Few), 0, 0);
                RenderTexture.active = was;
                RenderTexture.ReleaseTemporary(small);
                Color[] all = read.GetPixels(); // from the bottom up
                Object.DestroyImmediate(read);
                Color Mean(int from, int to)
                {
                    Color sum = default;
                    for (int n = from * Few; n < to * Few; n++) sum += all[n];
                    return sum / ((to - from) * Few);
                }
                (above, level, around) = (Mean(Few * 3 / 4, Few), Mean(Few * 2 / 5, Few * 3 / 5), Mean(0, Few));
            }
            catch { Dispose(); throw; }
            finally { Object.DestroyImmediate(saved); Object.DestroyImmediate(undo); }
        }

        /// <summary>What a camera wrote in a JPG: which way it was held (1 to 8), and its lens as on a 35 mm camera (mm).</summary>
        static (int Way, float Lens) Notes(byte[] file)
        {
            (int way, float lens) = (1, 0);
            try
            {
                for (int at = 2; at + 4 < file.Length && file[at] == 0xFF && file[0] == 0xFF; at += 2 + (file[at + 2] << 8 | file[at + 3]))
                {
                    if (file[at + 1] != 0xE1 || file[at + 4] != 'E' || file[at + 5] != 'x') continue;
                    int start = at + 10;
                    bool back = file[start] == 'I';
                    int Number(int place, int size) { int sum = 0; for (int n = 0; n < size; n++) sum |= file[start + place + n] << 8 * (back ? n : size - 1 - n); return sum; }
                    void Read(int list)
                    {
                        for (int n = 0, all = Number(list, 2); n < all; n++)
                        {
                            int line = list + 2 + 12 * n;
                            switch (Number(line, 2))
                            {
                                case 0x0112: way = Number(line + 8, 2); break;
                                case 0xA405: lens = Number(line + 8, 2); break;
                                case 0x8769: Read(Number(line + 8, 4)); break;
                            }
                        }
                    }
                    Read(Number(4, 4));
                    break;
                }
            }
            catch (IndexOutOfRangeException) { } // a file that isn't what it says. The photo itself can still be fine
            return (way is >= 1 and <= 8 ? way : 1, lens);
        }

        public void Dispose() { if (picture != null) Object.DestroyImmediate(picture); }
    }
}
