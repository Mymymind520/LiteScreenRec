using System;
using System.Runtime.InteropServices;

namespace QingLu
{
    internal sealed class Mp4 : IDisposable
    {
        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IntPtr attrs, int capacity);
        [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat.dll")] static extern int MFCreateSample(out IntPtr sample);
        [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(int bytes, out IntPtr buffer);
        [DllImport("mfreadwrite.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attrs, out IntPtr writer);
        [DllImport("kernel32.dll", EntryPoint="RtlMoveMemory")]
        static extern void CopyMemory(IntPtr dest, IntPtr src, UIntPtr size);

        delegate int SetGuid(IntPtr p, ref Guid key, ref Guid value);
        delegate int Set32(IntPtr p, ref Guid key, int value);
        delegate int Set64(IntPtr p, ref Guid key, long value);
        delegate int AddStream(IntPtr p, IntPtr type, out int index);
        delegate int SetInput(IntPtr p, int index, IntPtr type, IntPtr parameters);
        delegate int Simple(IntPtr p);
        delegate int SetTime(IntPtr p, long value);
        delegate int SetLength(IntPtr p, int size);
        delegate int AddBuffer(IntPtr p, IntPtr buffer);
        delegate int WriteSample(IntPtr p, int index, IntPtr sample);
        delegate int LockBuffer(IntPtr p, out IntPtr ptr, IntPtr capacity, IntPtr used);

        static void Set(IntPtr attrs, string name, string value)
        {
            Guid k = new Guid(name), v = new Guid(value);
            Com.Check(Com.Method<SetGuid>(attrs, 24)(attrs, ref k, ref v));
        }
        static void Set(IntPtr attrs, string name, int value)
        {
            Guid k = new Guid(name);
            Com.Check(Com.Method<Set32>(attrs, 21)(attrs, ref k, value));
        }
        static void Pair(IntPtr attrs, string name, int a, int b)
        {
            Guid k = new Guid(name);
            Com.Check(Com.Method<Set64>(attrs, 22)(attrs, ref k, ((long)a << 32) | (uint)b));
        }

        IntPtr writer;
        int index;
        bool started, writing;
        public int Bitrate { get; private set; }
        public const int Fps = 30;
        public static long TicksAt(long index) { return index * TimeSpan.TicksPerSecond / Fps; }

        public int Frames { get; private set; }
        public bool HardwareRequested { get; private set; }

        public Mp4(string path, int w, int h, int quality)
        {
            // At 1080p: 3.5 / 7.5 / 15 Mbps. Avoid starving text in small crops.
            double scale = Math.Pow((double)w*h/(1920*1080), 0.82);
            Bitrate = (int)(new double[]{3.5, 7.5, 15}[quality] * 1000000 * Math.Max(0.12, scale));
            Com.Check(MFStartup(0x00020070, 0));
            started = true;
            try
            {
                try { Open(path, w, h, true); }
                catch (COMException)
                {
                    Com.Release(ref writer);
                    Open(path, w, h, false);
                }
            }
            catch { Dispose(); throw; }
        }

        void Open(string path, int w, int h, bool hardware)
        {
            IntPtr attrs = IntPtr.Zero, output = IntPtr.Zero, input = IntPtr.Zero;
            try
            {
                Com.Check(MFCreateAttributes(out attrs, 3));
                // MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, MF_LOW_LATENCY.
                // Leave throttling enabled to bound memory under encoder load.
                Set(attrs, "a634a91c-822b-41b9-a494-4de4643612b0", hardware ? 1 : 0);
                Set(attrs, "9c27891a-ed7a-40e1-88e8-b22727a024ee", 1);
                Com.Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, attrs, out writer));
                Com.Check(MFCreateMediaType(out output));
                Format(output, w, h, "34363248"); // H264
                Set(output, "20332624-fb0d-4d9e-bd0d-cbf6786c102e", Bitrate);
                Set(output, "ad76a80b-2d5c-4e0b-b375-64e520137036", 100); // High profile
                Com.Check(Com.Method<AddStream>(writer, 3)(writer, output, out index));
                Com.Check(MFCreateMediaType(out input));
                Format(input, w, h, "3231564e"); // NV12
                Set(input, "644b4e48-1e02-4516-b0eb-c01ca9d49ac6", w);
                Set(input, "c9173739-5e56-461c-b713-46fb995cb95f", 1);
                Com.Check(Com.Method<SetInput>(writer, 4)(writer, index, input, IntPtr.Zero));
                Com.Check(Com.Method<Simple>(writer, 5)(writer));
                HardwareRequested = hardware;
                writing = true;
            }
            finally { Com.Release(ref input); Com.Release(ref output); Com.Release(ref attrs); }
        }

        static void Format(IntPtr type, int w, int h, string fourcc)
        {
            Set(type, "48eba18e-f8c9-4687-bf11-0a74c9f96a8f", "73646976-0000-0010-8000-00aa00389b71");
            Set(type, "f7e34c9a-42e8-4714-b74b-cb29d72c35e5", fourcc + "-0000-0010-8000-00aa00389b71");
            Pair(type, "1652c33d-d6b2-4012-b834-72030849a37d", w, h);
            Pair(type, "c459a2e8-3d2c-4e44-b132-fee5156c7bb0", Fps, 1);
            Pair(type, "c6376a1e-8d0a-4027-be45-6d9a0ad39bb6", 1, 1);
            Set(type, "e2724bb8-e676-4806-b4b2-a8d6efb44ccd", 2); // progressive
            Set(type, "3e23d450-2c75-4d25-a00e-b91670d12327", 1); // BT.709
            Set(type, "5fb0fce9-be5c-4935-a811-ec838f8eed93", 5); // BT.709 transfer
            Set(type, "dbfbe4d7-0740-4ee0-8192-850ab0e21935", 2);
            Set(type, "c21b8ee5-b956-4071-8daf-325edf5cab11", 2); // studio range
        }

        public static IntPtr CopyFrame(IntPtr data, int length)
        {
            IntPtr buffer, dest;
            Com.Check(MFCreateMemoryBuffer(length, out buffer));
            try
            {
                Com.Check(Com.Method<LockBuffer>(buffer, 3)(buffer, out dest, IntPtr.Zero, IntPtr.Zero));
                try { CopyMemory(dest, data, (UIntPtr)length); }
                finally { Com.Check(Com.Method<Simple>(buffer, 4)(buffer)); }
                Com.Check(Com.Method<SetLength>(buffer, 6)(buffer, length));
                return buffer;
            }
            catch { Com.Release(ref buffer); throw; }
        }

        // Output time only advances when a frame is actually encoded.
        // Integer boundaries avoid cumulative rounding drift on long recordings.
        public void Write(IntPtr buffer)
        {
            long pts = TicksAt(Frames);
            long duration = TicksAt(Frames + 1L) - pts;
            IntPtr sample;
            Com.Check(MFCreateSample(out sample));
            try
            {
                Com.Check(Com.Method<AddBuffer>(sample, 42)(sample, buffer));
                Com.Check(Com.Method<SetTime>(sample, 36)(sample, pts));
                Com.Check(Com.Method<SetTime>(sample, 38)(sample, duration));
                Com.Check(Com.Method<WriteSample>(writer, 6)(writer, index, sample));
                Frames++;
            }
            finally { Com.Release(ref sample); }
        }

        public void Finish()
        {
            if (!writing) return;
            writing = false;
            Com.Check(Com.Method<Simple>(writer, 11)(writer));
        }

        public void Dispose()
        {
            if (writing) Com.Method<Simple>(writer, 11)(writer);
            writing = false;
            Com.Release(ref writer);
            if (started) MFShutdown();
            started = false;
        }
    }
}
