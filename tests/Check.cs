using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using QingLu;

// Exercise the same code as the EXE, only against a purpose-built color test card.
class Check : Form
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    readonly Stopwatch time = new Stopwatch();
    readonly Timer timer = new Timer { Interval = 35 };
    readonly string mode;
    readonly Recorder recorder;
    int phase;
    TimeSpan cpu;

    [STAThread]
    static int Main(string[] args)
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        Application.EnableVisualStyles();
        Application.Run(new Check(args[0]));
        return Environment.ExitCode;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    Check(string test)
    {
        mode = test;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Rectangle display = Screen.PrimaryScreen.Bounds;
        Bounds = new Rectangle(display.X+30, display.Y+45, 672, 392);
        if (test.Contains("full")) Bounds = display;
        TopMost = true;
        if (test.Contains("bench")) { TopMost=false; Bounds=new Rectangle(-1872,0,1920,1080); }
        ShowInTaskbar = false;
        DoubleBuffered = true;
        BackColor = Color.Navy;
        string folder = Path.GetFullPath("build\\" + test);
        var settings = new Settings { Window = test.Contains("region") ? IntPtr.Zero : Handle,
            Region = new Rectangle(Left+16,Top+16,640,360), Display = display, Variable = !test.Contains("fixed"),
            Quality = test.Contains("low") ? 0 : test.Contains("high") ? 2 : 1, Folder = folder };
        if (mode.Contains("small")) settings.Region = new Rectangle(Left+40,Top+40,64,64);
        if (mode.Contains("odd")) settings.Region = new Rectangle(Left+12,Top+14,642,362);
        recorder = new Recorder(settings);
        recorder.Started = delegate {
            Console.WriteLine("Started {0}x{1} {2}bps WARP={3}",recorder.Width,recorder.Height,recorder.Bitrate,recorder.SoftwareGpu);
            cpu = Process.GetCurrentProcess().TotalProcessorTime;
            time.Start();
        };
        recorder.Completed = delegate(Exception e) {
            if (e != null) { Console.WriteLine(e); Environment.ExitCode=1; }
            else
            {
                Console.WriteLine("Frames={0} Elapsed={1} CPU={2} Path={3} Playback={4}",recorder.Frames,recorder.Elapsed,
                    Process.GetCurrentProcess().TotalProcessorTime-cpu, recorder.Output,recorder.Playback);
                if (mode.Contains("fixed"))
                {
                    if (Math.Abs((recorder.Playback-recorder.Elapsed).TotalSeconds)>0.1) Environment.ExitCode=2;
                }
                else if (mode.Contains("static") && recorder.Frames!=1 ||
                         mode.Contains("pause") && recorder.Frames!=4 ||
                         recorder.Playback.TotalSeconds>recorder.Elapsed.TotalSeconds+0.04)
                    Environment.ExitCode=2;
            }
            BeginInvoke(new Action(Close));
        };
        timer.Tick += delegate {
            if (!time.IsRunning) return;
            long t = time.ElapsedMilliseconds;
            int p = mode.Contains("motion") ? (int)t / 40 : mode.Contains("static") ? 0 : t<800 ? 0 : t<1800 ? 1 : 2;
            if (mode.Contains("pause")) p=t<3000 ? 0 : t<13000 ? 1 : t<16000 ? 2 : 3;
            if (p != phase)
            {
                phase = p;
                if (test.Contains("resize") && p == 1) Size = new Size(600,300);
                if (test.Contains("bench")) Invalidate(new Rectangle(1872,0,48,200));
                else Invalidate();
            }
            if (t >= (mode.Contains("pause") ? 20000 : mode.Contains("long") ? 15000 : 3100)) { timer.Stop(); recorder.Stop(); }
        };
        Shown += delegate { Refresh(); timer.Start(); recorder.Start(); };
        if (test.Contains("window") && !test.Contains("bench")) Location = new Point(display.Right-Width-10,display.Bottom-Height-10);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.FillRectangle(new Brush[]{Brushes.Red,Brushes.Lime,Brushes.Blue}[phase%3],e.ClipRectangle);
        e.Graphics.FillRectangle(Brushes.White, 32,32, 60,40);
        e.Graphics.FillRectangle(Brushes.Black, 0,0, 16,16);
    }
}
