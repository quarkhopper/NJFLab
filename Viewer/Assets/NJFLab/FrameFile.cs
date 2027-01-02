using System;
using System.IO;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>One saved moment of the simulator. Frame.cs in the simulator says what's in the file.</summary>
    public sealed class FrameFile
    {
        public double Time;
        public Vector3[] Points;
        public int[] Tets;
        public Vector3 Low;
        public float Cell;
        public int Wide, High, Deep;
        /// <summary>Temperature (K) and soot (g/m3) as half floats, just like the graphics card wants them.</summary>
        public byte[] Fire;
        /// <summary>The wind in x, y and z and the speed of the small eddies (m/s), as half floats too. Null if the file doesn't have them.</summary>
        public byte[] Flow;
        /// <summary>Drops of water (g/m3), as half floats. Null if there are none.</summary>
        public byte[] Fog;
        /// <summary>Dust (g/m3, as if all of it was fine), as half floats. Null if there is none.</summary>
        public byte[] Dust;
        /// <summary>Where the pieces of broken buildings are: x, y and z, and then the x, y, z and w of a quaternion. Null if nothing can break.</summary>
        public float[] Moved;

        /// <summary>For each of those pieces how the air pushes on it (N, in x, y and z), and how hard its joints are pulled: 1 is cracking, and -1 is loose. Null in older frames.</summary>
        public float[] Forces;

        /// <summary>For each of those pieces how hot it is (K), and how much gas came off when it burned (kg/m2). Null in older frames.</summary>
        public float[] Burnt;

        /// <param name="flow">Without the wind it's faster, and takes half the memory.</param>
        public static FrameFile Load(string file, bool flow = true)
        {
            using var from = new BinaryReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20));
            string format = new string(from.ReadChars(4));
            if (format != "NJF1" && format != "NJF2" && format != "NJF3" && format != "NJF4" && format != "NJF5") throw new InvalidDataException($"{file} isn't a frame of NJFLab");
            var f = new FrameFile { Time = from.ReadDouble(), Points = new Vector3[from.ReadInt32()], Tets = new int[from.ReadInt32() * 4] };
            for (int i = 0; i < f.Points.Length; i++) f.Points[i] = new Vector3(from.ReadSingle(), from.ReadSingle(), from.ReadSingle());
            Buffer.BlockCopy(from.ReadBytes(f.Tets.Length * 4), 0, f.Tets, 0, f.Tets.Length * 4);
            (f.Moved, f.Forces, f.Burnt) = (Floats(".njp"), Floats(".njl"), Floats(".njh"));
            float[] Floats(string kind)
            {
                string next = Path.ChangeExtension(file, kind);
                if (!File.Exists(next)) return null;
                byte[] all = File.ReadAllBytes(next);
                var values = new float[all.Length / 4];
                Buffer.BlockCopy(all, 0, values, 0, all.Length);
                return values;
            }
            if (format == "NJF1") return f;
            (f.Wide, f.High, f.Deep) = (from.ReadInt32(), from.ReadInt32(), from.ReadInt32());
            f.Low = new Vector3(from.ReadSingle(), from.ReadSingle(), from.ReadSingle());
            f.Cell = from.ReadSingle();
            f.Fire = from.ReadBytes(4 * f.Wide * f.High * f.Deep);
            bool flows = format == "NJF3" || format == "NJF4" || format == "NJF5";
            if (flows && flow) f.Flow = from.ReadBytes(8 * f.Wide * f.High * f.Deep);
            else if (flows) from.BaseStream.Seek(8L * f.Wide * f.High * f.Deep, SeekOrigin.Current);
            if (format == "NJF4" || format == "NJF5") f.Fog = from.ReadBytes(2 * f.Wide * f.High * f.Deep);
            if (format == "NJF5") f.Dust = from.ReadBytes(2 * f.Wide * f.High * f.Deep);
            if (flows && from.BaseStream.Length - from.BaseStream.Position >= 24)
            {
                var ends = new float[6];
                for (int n = 0; n < 6; n++) ends[n] = from.ReadSingle();
                f.FadeOut(f.Fog, ends);
                f.FadeOut(f.Dust, ends);
            }
            return f;
        }

        /// <summary>Fog and dust go on where the scene ends, and we don't know how. So they get thinner on the way there, instead of ending in a flat wall.</summary>
        void FadeOut(byte[] values, float[] ends)
        {
            if (values == null) return;
            float[] x = Parts(0, Wide), y = Parts(1, High), z = Parts(2, Deep);
            System.Threading.Tasks.Parallel.For(0, Deep, c =>
            {
                for (int b = 0, i = 2 * c * Wide * High; b < High; b++)
                    for (int a = 0; a < Wide; a++, i += 2)
                    {
                        float part = x[a] * y[b] * z[c];
                        if (part >= 1) continue;
                        ushort less = Mathf.FloatToHalf(part * Mathf.HalfToFloat((ushort)(values[i] | values[i + 1] << 8)));
                        (values[i], values[i + 1]) = ((byte)less, (byte)(less >> 8));
                    }
            });

            float[] Parts(int axis, int many)
            {
                var parts = new float[many];
                for (int n = 0; n < many; n++)
                {
                    float at = Low[axis] + (n + 0.5f) * Cell;
                    parts[n] = From(at - ends[axis], ends[axis]) * From(ends[axis + 3] - at, ends[axis + 3]);
                }
                return parts;
            }
            static float From(float far, float end) => float.IsInfinity(end) ? 1 : Mathf.SmoothStep(0, 1, far / (0.25f * Mathf.Abs(end)));
        }
    }
}
