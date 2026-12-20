using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Graphics.DirectX.Direct3D11;

namespace QingLu
{
    // D3D11 resources live on the capture thread. Only an NV12 frame that
    // needs encoding crosses to system memory. A repeat costs a 4-byte read.
    internal sealed class Gpu : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct TextureDesc
        {
            public int Width, Height, Levels, ArraySize, Format, Samples, Quality, Usage, Bind, Cpu, Misc;
        }
        [StructLayout(LayoutKind.Sequential)] struct BufferDesc
        {
            public int Bytes, Usage, Bind, Cpu, Misc, Stride;
        }
        [StructLayout(LayoutKind.Sequential)] struct ViewDesc
        {
            public int Format, Dimension, First, Count, Flags;
        }
        [StructLayout(LayoutKind.Sequential)] struct Box
        {
            public int Left, Top, Front, Right, Bottom, Back;
        }
        [StructLayout(LayoutKind.Sequential)] struct Mapped
        {
            public IntPtr Data;
            public int RowPitch, DepthPitch;
        }
        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr module, int flags, int[] levels,
            int count, int sdk, out IntPtr device, out int level, out IntPtr context);
        [DllImport("d3dcompiler_47.dll", CharSet=CharSet.Ansi, ExactSpelling=true)]
        static extern int D3DCompile(byte[] data, UIntPtr size, string file, IntPtr macros, IntPtr include,
            string function, string profile, uint flags, uint flags2, out IntPtr code, out IntPtr errors);

        delegate int Protect(IntPtr p, int on);
        delegate int CreateBuffer(IntPtr p, ref BufferDesc desc, IntPtr data, out IntPtr buffer);
        delegate int CreateTexture(IntPtr p, ref TextureDesc desc, IntPtr data, out IntPtr texture);
        delegate int CreateReadView(IntPtr p, IntPtr resource, IntPtr desc, out IntPtr view);
        delegate int CreateWriteView(IntPtr p, IntPtr resource, ref ViewDesc desc, out IntPtr view);
        delegate int CreateShader(IntPtr p, IntPtr data, UIntPtr length, IntPtr linkage, out IntPtr shader);
        delegate void CopyRegion(IntPtr p, IntPtr dest, int di, int x, int y, int z, IntPtr src, int si, ref Box box);
        delegate void Copy(IntPtr p, IntPtr dest, IntPtr src);
        delegate void Clear(IntPtr p, IntPtr view, int[] values);
        delegate void SetReads(IntPtr p, int start, int count, ref IntPtr view);
        delegate void SetWrites(IntPtr p, int start, int count, IntPtr[] views, IntPtr initialCounts);
        delegate void SetShader(IntPtr p, IntPtr shader, IntPtr classes, int count);
        delegate void Dispatch(IntPtr p, int x, int y, int z);
        delegate int Map(IntPtr p, IntPtr resource, int index, int mode, int flags, out Mapped data);
        delegate void Unmap(IntPtr p, IntPtr resource, int index);
        delegate IntPtr BlobData(IntPtr p);
        delegate UIntPtr BlobSize(IntPtr p);
        delegate void ClearState(IntPtr p);

        IntPtr device, context, shader, texture, readView, nv12, previous, changed, staging, flagRead;
        readonly IntPtr[] views = new IntPtr[3];
        readonly int[] zero = new int[4];
        readonly int width, height, bytes;
        readonly bool compare;
        Size inputSize;
        public IDirect3DDevice CaptureDevice { get; private set; }
        public bool Software { get; private set; }

        public Gpu(int w, int h, bool variable)
        {
            width = w;
            height = h;
            bytes = checked(w*h*3/2);
            compare = variable;
            try
            {
                int level;
                int[] levels = { 0xb000 }; // feature level 11.0
                for (int driver = 1; ; driver = 5)
                {
                    int hr = D3D11CreateDevice(IntPtr.Zero, driver, IntPtr.Zero, 32, levels, 1, 7,
                        out device, out level, out context);
                    if (hr >= 0) break;
                    if (driver == 5) Com.Check(hr);
                    Software = true;
                }
                IntPtr mt = Com.Query(context, "9b7e4e00-342c-4106-a19f-4f2704f689f0");
                try { Com.Method<Protect>(mt, 5)(mt, 1); }
                finally { Com.Release(ref mt); }

                IntPtr dxgi = Com.Query(device, "54ec77fa-1377-44e6-8c32-88fd5f44c84c");
                try
                {
                    IntPtr winrt;
                    Com.Check(Interop.CreateDirect3D11DeviceFromDXGIDevice(dxgi, out winrt));
                    CaptureDevice = Com.Project<IDirect3DDevice>(winrt);
                }
                finally { Com.Release(ref dxgi); }

                Compile();
                nv12 = Buffer(bytes, false);
                staging = Buffer(bytes, true);
                views[0] = View(nv12, 57, bytes/2); // R16_UINT
                if (compare)
                {
                    previous = Buffer(width*height*4, false);
                    changed = Buffer(4, false);
                    flagRead = Buffer(4, true);
                    views[1] = View(previous, 42, width*height); // R32_UINT
                    views[2] = View(changed, 42, 1);
                    // Sentinel outside the range of packed 24-bit RGB.
                    Com.Method<Clear>(context, 51)(context, views[1], new int[]{-1,-1,-1,-1});
                }
                Com.Method<SetShader>(context, 69)(context, shader, IntPtr.Zero, 0);
                Com.Method<SetWrites>(context, 68)(context, 0, compare ? 3 : 1, views, IntPtr.Zero);
            }
            catch { Dispose(); throw; }
        }

        void Compile()
        {
            string source;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Convert.hlsl"))
            using (var reader = new StreamReader(stream)) source = reader.ReadToEnd();
            byte[] data = Encoding.ASCII.GetBytes("#define WIDTH " + width + "\n#define HEIGHT " + height +
                "\n#define COMPARE " + (compare ? 1 : 0) + "\n" + source);
            IntPtr code = IntPtr.Zero, errors = IntPtr.Zero;
            try
            {
                int hr = D3DCompile(data, (UIntPtr)data.Length, null, IntPtr.Zero, IntPtr.Zero, "main",
                    "cs_5_0", 0, 0, out code, out errors);
                if (hr < 0 && errors != IntPtr.Zero)
                    throw new InvalidOperationException(Marshal.PtrToStringAnsi(Com.Method<BlobData>(errors, 3)(errors)));
                Com.Check(hr);
                Com.Check(Com.Method<CreateShader>(device, 18)(device, Com.Method<BlobData>(code, 3)(code),
                    Com.Method<BlobSize>(code, 4)(code), IntPtr.Zero, out shader));
            }
            finally { Com.Release(ref errors); Com.Release(ref code); }
        }

        IntPtr Buffer(int size, bool read)
        {
            BufferDesc desc = new BufferDesc { Bytes = size, Usage = read ? 3 : 0, Bind = read ? 0 : 128,
                Cpu = read ? 0x20000 : 0 };
            IntPtr buffer;
            Com.Check(Com.Method<CreateBuffer>(device, 3)(device, ref desc, IntPtr.Zero, out buffer));
            return buffer;
        }

        IntPtr View(IntPtr buffer, int format, int count)
        {
            var desc = new ViewDesc { Format = format, Dimension = 1, Count = count };
            IntPtr view;
            Com.Check(Com.Method<CreateWriteView>(device, 8)(device, buffer, ref desc, out view));
            return view;
        }

        void Resize(Size size)
        {
            Com.Release(ref readView);
            Com.Release(ref texture);
            var desc = new TextureDesc { Width = size.Width, Height = size.Height, Levels = 1, ArraySize = 1,
                Format = 87, Samples = 1, Bind = 8 }; // BGRA8_UNORM, shader resource
            Com.Check(Com.Method<CreateTexture>(device, 5)(device, ref desc, IntPtr.Zero, out texture));
            Com.Check(Com.Method<CreateReadView>(device, 7)(device, texture, IntPtr.Zero, out readView));
            Com.Method<SetReads>(context, 67)(context, 0, 1, ref readView);
            inputSize = size;
        }

        Mapped Read(IntPtr dest, IntPtr src)
        {
            Mapped data;
            Com.Method<Copy>(context, 47)(context, dest, src);
            Com.Check(Com.Method<Map>(context, 14)(context, dest, 0, 1, 0, out data));
            return data;
        }

        // Returns an owned IMFMediaBuffer, or null for an unchanged frame.
        public IntPtr Convert(IDirect3DSurface surface, Rectangle area)
        {
            if (inputSize != area.Size) Resize(area.Size);
            IntPtr src = Interop.Texture(surface);
            try
            {
                var box = new Box { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom, Back = 1 };
                Com.Method<CopyRegion>(context, 46)(context, texture, 0, 0, 0, 0, src, 0, ref box);
            }
            finally { Com.Release(ref src); }
            if (compare) Com.Method<Clear>(context, 51)(context, views[2], zero);
            Com.Method<Dispatch>(context, 41)(context, (width+31)/32, (height+31)/32, 1);
            if (compare)
            {
                Mapped flag = Read(flagRead, changed);
                int value = Marshal.ReadInt32(flag.Data);
                Com.Method<Unmap>(context, 15)(context, flagRead, 0);
                if (value == 0) return IntPtr.Zero;
            }
            Mapped frame = Read(staging, nv12);
            try { return Mp4.CopyFrame(frame.Data, bytes); }
            finally { Com.Method<Unmap>(context, 15)(context, staging, 0); }
        }

        public void Dispose()
        {
            if (context != IntPtr.Zero) Com.Method<ClearState>(context, 110)(context);
            Com.Release(ref readView);
            Com.Release(ref texture);
            for (int i=0; i<views.Length; i++) Com.Release(ref views[i]);
            Com.Release(ref nv12);
            Com.Release(ref previous);
            Com.Release(ref changed);
            Com.Release(ref staging);
            Com.Release(ref flagRead);
            Com.Release(ref shader);
            if (CaptureDevice != null) { CaptureDevice.Dispose(); CaptureDevice = null; }
            Com.Release(ref context);
            Com.Release(ref device);
        }
    }
}
