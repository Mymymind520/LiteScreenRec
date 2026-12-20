using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace QingLu
{
    internal sealed class Settings
    {
        public IntPtr Window;
        public Rectangle Region; // physical desktop coordinates
        public Rectangle Display;
        public bool Variable;
        public int Quality;
        public string Folder;
    }

    internal sealed class Recorder
    {
        readonly Settings settings;
        readonly AutoResetEvent arrived = new AutoResetEvent(false);
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Stopwatch clock = new Stopwatch();
        long stopTime = -1;
        volatile bool closed;
        SizeInt32 poolSize;
        Rectangle crop;
        int frameCount;
        public int Frames { get { return Volatile.Read(ref frameCount); } }
        public TimeSpan Playback { get { return TimeSpan.FromTicks(Mp4.TicksAt(Frames)); } }
        public TimeSpan Elapsed { get { return clock.Elapsed; } }
        public string Output { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public DateTime StartTime { get; private set; }
        public bool SoftwareGpu { get; private set; }
        public bool SourceClosed { get { return closed; } }
        public int Bitrate { get; private set; }
        public Action Started;
        public Action<Exception> Completed;
        bool IsWindow { get { return settings.Window != IntPtr.Zero; } }

        public Recorder(Settings config) { settings = config; }

        public void Start()
        {
            var thread = new Thread(Run) { Name = "QingLu Capture" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }
        public void Stop()
        {
            Interlocked.CompareExchange(ref stopTime, clock.Elapsed.Ticks, -1);
            try { stop.Set(); } catch (ObjectDisposedException) { }
        }

        void OnFrame(Direct3D11CaptureFramePool sender, object args)
        {
            try { arrived.Set(); } catch (ObjectDisposedException) { }
        }
        void OnClosed(GraphicsCaptureItem item, object args) { closed = true; Stop(); }

        void Run()
        {
            Exception error = null;
            string temp = null;
            bool finished = false;
            try
            {
                if (!GraphicsCaptureSession.IsSupported())
                    throw new InvalidOperationException("此系统未启用 Windows 图形捕获。请检查系统版本及录屏权限。");
                var item = Resolve();
                int w = IsWindow ? poolSize.Width : crop.Width;
                int h = IsWindow ? poolSize.Height : crop.Height;
                double scale = Math.Min(1.0, Math.Min(4096.0/w, Math.Min(4096.0/h, Math.Sqrt(8847360.0/(w*(double)h)))));
                Width = (int)(w*scale) & ~1;
                Height = (int)(h*scale) & ~1;
                if (Width < 64 || Height < 64)
                    throw new InvalidOperationException("录制宽度和高度至少需要 64 像素。请扩大选区或还原窗口。");
                Directory.CreateDirectory(settings.Folder);
                temp = Path.Combine(settings.Folder, ".qinglu-" + Guid.NewGuid().ToString("N") + ".mp4");
                using (var gpu = new Gpu(Width, Height, settings.Variable))
                using (var mp4 = new Mp4(temp, Width, Height, settings.Quality))
                {
                    SoftwareGpu = gpu.Software;
                    Bitrate = mp4.Bitrate;
                    Capture(item, gpu, mp4);
                    mp4.Finish();
                    finished = mp4.Frames > 0;
                }
                if (finished)
                {
                    new Timeline().Apply(temp);
                    string stem = StartTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
                    for (int n=0; ; n++)
                    {
                        string path = Path.Combine(settings.Folder, stem + (n==0 ? "" : "_" + n) + ".mp4");
                        try { File.Move(temp, path); Output = path; break; }
                        catch (IOException) { if (!File.Exists(path)) throw; }
                    }
                }
            }
            catch (Exception e) { error = e; }
            finally
            {
                clock.Stop();
                stop.Dispose();
                arrived.Dispose();
                if (temp != null && File.Exists(temp))
                {
                    if (!finished && Frames == 0) { try { File.Delete(temp); } catch { } }
                    else if (Output == null)
                        error = new IOException((error == null ? "" : error.Message) + "\n已保留临时文件，可能不完整。\n" + temp, error);
                }
                if (Completed != null) Completed(error);
            }
        }

        GraphicsCaptureItem Resolve()
        {
            IntPtr handle = settings.Window;
            if (IsWindow)
            {
                if (!Interop.IsWindow(handle) || Interop.IsIconic(handle))
                    throw new InvalidOperationException("所选窗口已关闭或最小化，请还原窗口后重试。");
            }
            else
            {
                if (!settings.Display.Contains(settings.Region))
                    throw new InvalidOperationException("选区需位于同一台显示器内。");
                handle = Interop.MonitorFromPoint(settings.Region.Location, 0);
                crop = settings.Region;
                crop.Offset(-settings.Display.X, -settings.Display.Y);
            }
            if (handle == IntPtr.Zero) throw new InvalidOperationException("显示器已断开，请重新框选。");
            var item = Interop.Item(handle, IsWindow);
            poolSize = item.Size;
            if (!IsWindow && (poolSize.Width != settings.Display.Width || poolSize.Height != settings.Display.Height))
                throw new InvalidOperationException("显示设置已改变，请重新框选区域。");
            return item;
        }

        void Capture(GraphicsCaptureItem item, Gpu gpu, Mp4 mp4)
        {
            using (var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(gpu.CaptureDevice,
                DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, poolSize))
            using (var session = pool.CreateCaptureSession(item))
            {
                item.Closed += OnClosed;
                pool.FrameArrived += OnFrame;
                bool fineTimer = false, listening = true;
                IntPtr pending = IntPtr.Zero;
                try
                {
                    session.StartCapture();
                    var events = new WaitHandle[] { stop, arrived };
                    var startup = Stopwatch.StartNew();
                    while (pending == IntPtr.Zero)
                    {
                        if (WaitHandle.WaitAny(events, 500) == 0) return;
                        if (startup.ElapsedMilliseconds > 8000)
                            throw new TimeoutException("没有收到画面。请确认窗口正常显示且允许捕获。");
                        pending = Take(pool, gpu);
                    }
                    if (stop.WaitOne(0)) return;
                    StartTime = DateTime.Now;
                    clock.Start();
                    if (Started != null) Started();
                    if (settings.Variable)
                    {
                        // Keep the first image exactly once. Sleep until WGC signals a
                        // new frame. Rapid updates share a sampling slot, so 60/144 Hz
                        // displays cannot turn continuous motion into slow playback.
                        WriteChange(mp4, ref pending);
                        long nextSlot = 1;
                        while (WaitHandle.WaitAny(events) == 1)
                        {
                            long due = Mp4.TicksAt(nextSlot) - clock.Elapsed.Ticks;
                            if (due > 0 && stop.WaitOne((int)((due+9999)/10000))) break;
                            long now = clock.Elapsed.Ticks;
                            pending = Take(pool, gpu);
                            if (pending == IntPtr.Zero) continue;
                            nextSlot = Math.Max(nextSlot + 1, now * Mp4.Fps / TimeSpan.TicksPerSecond + 1);
                            WriteChange(mp4, ref pending);
                        }
                        // Stop never duplicates the last image or extends its duration.
                    }
                    else
                    {
                        pool.FrameArrived -= OnFrame;
                        listening = false;
                        fineTimer = Interop.timeBeginPeriod(1) == 0;
                        while (true)
                        {
                            long due = Mp4.TicksAt(mp4.Frames) - clock.Elapsed.Ticks;
                            if (due > 0 && stop.WaitOne((int)((due+9999)/10000))) break;
                            if (mp4.Frames != 0 && stop.WaitOne(0)) break;
                            if (mp4.Frames != 0) Replace(ref pending, Take(pool, gpu));
                            // Fixed mode fills missed timestamps to preserve wall time.
                            long until = clock.Elapsed.Ticks;
                            do
                            {
                                mp4.Write(pending);
                                Volatile.Write(ref frameCount, mp4.Frames);
                            } while (Mp4.TicksAt(mp4.Frames) <= until && !stop.WaitOne(0));
                        }
                        long end = Interlocked.Read(ref stopTime);
                        while (Mp4.TicksAt(mp4.Frames) < end) mp4.Write(pending);
                    }
                    Volatile.Write(ref frameCount, mp4.Frames);
                }
                finally
                {
                    clock.Stop();
                    if (fineTimer) Interop.timeEndPeriod(1);
                    Com.Release(ref pending);
                    if (listening) pool.FrameArrived -= OnFrame;
                    item.Closed -= OnClosed;
                }
            }
        }

        void WriteChange(Mp4 mp4, ref IntPtr frame)
        {
            try
            {
                mp4.Write(frame);
                Volatile.Write(ref frameCount, mp4.Frames);
            }
            finally { Com.Release(ref frame); }
        }

        static void Replace(ref IntPtr pending, IntPtr fresh)
        {
            if (fresh == IntPtr.Zero) return;
            Com.Release(ref pending);
            pending = fresh;
        }

        IntPtr Take(Direct3D11CaptureFramePool pool, Gpu gpu)
        {
            Direct3D11CaptureFrame frame = pool.TryGetNextFrame();
            if (frame == null) return IntPtr.Zero;
            SizeInt32 size;
            try
            {
                // Drain at most one older frame from our two-frame queue.
                var newer = pool.TryGetNextFrame();
                if (newer != null) { frame.Dispose(); frame = newer; }
                size = frame.ContentSize;
                if (size.Width <= 0 || size.Height <= 0) return IntPtr.Zero;
                if (poolSize.Width == size.Width && poolSize.Height == size.Height)
                {
                    var area = IsWindow ? new Rectangle(0,0,size.Width,size.Height) : crop;
                    return gpu.Convert(frame.Surface, area);
                }
            }
            finally { frame.Dispose(); }
            if (!IsWindow) { closed = true; Stop(); return IntPtr.Zero; }
            poolSize = size;
            pool.Recreate(gpu.CaptureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            return IntPtr.Zero;
        }
    }
}
