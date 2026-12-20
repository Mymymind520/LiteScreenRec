using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;

namespace QingLu
{
    // All native interfaces here have the Windows SDK's COM ABI. Own each
    // returned IUnknown reference until Release, including on startup errors.
    internal static class Com
    {
        static class Cache<T>
        {
            [ThreadStatic] internal static Dictionary<IntPtr, T> Methods;
        }

        public static T Method<T>(IntPtr obj, int index)
        {
            IntPtr address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), index * IntPtr.Size);
            var methods = Cache<T>.Methods ?? (Cache<T>.Methods = new Dictionary<IntPtr, T>());
            T fn;
            if (!methods.TryGetValue(address, out fn))
                methods[address] = fn = (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
            return fn;
        }

        public static void Check(int hr)
        {
            if (hr < 0) Marshal.ThrowExceptionForHR(hr, new IntPtr(-1));
        }

        public static void Release(ref IntPtr obj)
        {
            if (obj != IntPtr.Zero) Marshal.Release(obj);
            obj = IntPtr.Zero;
        }

        public static IntPtr Query(IntPtr obj, string iid)
        {
            IntPtr result;
            Guid id = new Guid(iid);
            Check(Marshal.QueryInterface(obj, ref id, out result));
            return result;
        }

        public static T Project<T>(IntPtr p)
        {
            try { return (T)Marshal.GetObjectForIUnknown(p); }
            finally { Marshal.Release(p); }
        }
    }

    internal static class Interop
    {
        [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IGraphicsCaptureItemInterop
        {
            IntPtr CreateForWindow(IntPtr hwnd, ref Guid iid);
            IntPtr CreateForMonitor(IntPtr monitor, ref Guid iid);
        }

        [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDirect3DDxgiInterfaceAccess
        {
            IntPtr GetInterface(ref Guid iid);
        }

        public static GraphicsCaptureItem Item(IntPtr handle, bool window)
        {
            var activation = WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
            var factory = (IGraphicsCaptureItemInterop)activation;
            Guid id = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            return Com.Project<GraphicsCaptureItem>(window ? factory.CreateForWindow(handle, ref id)
                                                           : factory.CreateForMonitor(handle, ref id));
        }

        public static IntPtr Texture(IDirect3DSurface surface)
        {
            Guid id = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            return ((IDirect3DDxgiInterfaceAccess)surface).GetInterface(ref id);
        }

        [DllImport("d3d11.dll")]
        public static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr device, out IntPtr result);

        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(System.Drawing.Point point, int flags);
        [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr hwnd, int affinity);
        [DllImport("winmm.dll")] public static extern int timeBeginPeriod(int milliseconds);
        [DllImport("winmm.dll")] public static extern int timeEndPeriod(int milliseconds);
    }
}
