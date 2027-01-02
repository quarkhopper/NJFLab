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

        public static FrameFile Load(string file)
        {
            using var from = new BinaryReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20));
            string kind = new string(from.ReadChars(4));
            if (kind != "NJF1" && kind != "NJF2" && kind != "NJF3" && kind != "NJF4" && kind != "NJF5") throw new InvalidDataException($"{file} isn't a frame of NJFLab");
            var f = new FrameFile { Time = from.ReadDouble(), Points = new Vector3[from.ReadInt32()], Tets = new int[from.ReadInt32() * 4] };
            for (int i = 0; i < f.Points.Length; i++) f.Points[i] = new Vector3(from.ReadSingle(), from.ReadSingle(), from.ReadSingle());
            Buffer.BlockCopy(from.ReadBytes(f.Tets.Length * 4), 0, f.Tets, 0, f.Tets.Length * 4);
            if (kind == "NJF1") return f;
            (f.Wide, f.High, f.Deep) = (from.ReadInt32(), from.ReadInt32(), from.ReadInt32());
            f.Low = new Vector3(from.ReadSingle(), from.ReadSingle(), from.ReadSingle());
            f.Cell = from.ReadSingle();
            f.Fire = from.ReadBytes(4 * f.Wide * f.High * f.Deep);
            if (kind == "NJF3" || kind == "NJF4" || kind == "NJF5") f.Flow = from.ReadBytes(8 * f.Wide * f.High * f.Deep);
            if (kind == "NJF4" || kind == "NJF5") f.Fog = from.ReadBytes(2 * f.Wide * f.High * f.Deep);
            if (kind == "NJF5") f.Dust = from.ReadBytes(2 * f.Wide * f.High * f.Deep);
            return f;
        }
    }
}
