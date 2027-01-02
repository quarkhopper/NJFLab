using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Writes a video with Media Foundation, that's a part of Windows. So nothing has to be installed, and it works in the
    /// finished app too. It calls its functions by their place in the list that each object starts with, like Graphics.cs
    /// in the simulator does.
    /// </summary>
    public sealed unsafe class Mp4 : IDisposable
    {
        [DllImport("mfplat")] static extern int MFStartup(uint version, uint how);
        [DllImport("mfplat")] static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat")] static extern int MFCreateSample(out IntPtr sample);
        [DllImport("mfplat")] static extern int MFCreateMemoryBuffer(uint size, out IntPtr buffer);
        [DllImport("mfreadwrite", CharSet = CharSet.Unicode)] static extern int MFCreateSinkWriterFromURL(string file, IntPtr stream, IntPtr attributes, out IntPtr writer);

        static readonly Guid Major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), BitRate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e"),
            Interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"),
            PixelShape = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Stride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
            Video = new("73646976-0000-0010-8000-00aa00389b71"), H264 = new("34363248-0000-0010-8000-00aa00389b71"), Rgb32 = new("00000016-0000-0010-8000-00aa00389b71");

        readonly int width, height;
        readonly long each; // in parts of 100 ns
        IntPtr writer;
        long at;

        static void Check(int result) => Marshal.ThrowExceptionForHR(result);
        static void* Of(IntPtr it, int n) => (*(void***)it)[n];
        static void Release(IntPtr it) { if (it != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Of(it, 2))(it); }
        static void Set(IntPtr it, Guid what, uint value) => Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Of(it, 21))(it, &what, value));
        static void Set(IntPtr it, Guid what, uint high, uint low) => Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)Of(it, 22))(it, &what, (ulong)high << 32 | low));
        static void Set(IntPtr it, Guid what, Guid value) => Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Of(it, 24))(it, &what, &value));

        /// <summary>The width and the height have to be even.</summary>
        public Mp4(string file, int width, int height, int framesPerSecond, double megabits = 24)
        {
            (this.width, this.height, each) = (width, height, 10000000L / framesPerSecond);
            Check(MFStartup(0x20070, 0));
            Check(MFCreateSinkWriterFromURL(file, IntPtr.Zero, IntPtr.Zero, out writer));
            IntPtr Kind(Guid of)
            {
                Check(MFCreateMediaType(out var type));
                Set(type, Major, Video);
                Set(type, Sub, of);
                Set(type, Interlace, 2); // whole frames
                Set(type, FrameSize, (uint)width, (uint)height);
                Set(type, FrameRate, (uint)framesPerSecond, 1);
                Set(type, PixelShape, 1, 1);
                return type;
            }
            IntPtr to = Kind(H264), from = Kind(Rgb32);
            try
            {
                Set(to, BitRate, (uint)(megabits * 1e6));
                Set(from, Stride, unchecked((uint)(-width * 4))); // Unity starts at the bottom
                uint stream;
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)Of(writer, 3))(writer, to, &stream));
                Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Of(writer, 4))(writer, 0, from, IntPtr.Zero));
                Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Of(writer, 5))(writer));
            }
            finally { Release(to); Release(from); }
        }

        /// <summary>A picture in BGRA32, as large as the video.</summary>
        public void Add(Texture2D picture)
        {
            var from = picture.GetRawTextureData<byte>();
            int size = width * height * 4;
            if (picture.format != TextureFormat.BGRA32 || from.Length < size) throw new ArgumentException("This picture doesn't fit in the video");
            Check(MFCreateMemoryBuffer((uint)size, out var buffer));
            IntPtr sample = IntPtr.Zero;
            try
            {
                byte* to;
                Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)Of(buffer, 3))(buffer, &to, null, null));
                Buffer.MemoryCopy(Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(from), to, size, size);
                Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Of(buffer, 4))(buffer));
                Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Of(buffer, 6))(buffer, (uint)size));
                Check(MFCreateSample(out sample));
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Of(sample, 42))(sample, buffer));
                Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Of(sample, 36))(sample, at));
                Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Of(sample, 38))(sample, each));
                Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)Of(writer, 6))(writer, 0, sample));
                at += each;
            }
            finally { Release(sample); Release(buffer); }
        }

        public void Dispose()
        {
            if (writer == IntPtr.Zero) return;
            int result = at > 0 ? ((delegate* unmanaged[Stdcall]<IntPtr, int>)Of(writer, 11))(writer) : 0;
            Release(writer);
            writer = IntPtr.Zero;
            Check(result);
        }
    }
}
