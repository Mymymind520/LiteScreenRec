using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("轻录")]
[assembly: AssemblyDescription("区域与窗口录屏")]
[assembly: AssemblyProduct("轻录 QingLu")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace QingLu
{
    internal sealed partial class App
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,int mods,int key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();

        readonly Window main;
        readonly string config = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"QingLu.ini");
        readonly Settings settings = new Settings { Quality=1 };
        readonly DispatcherTimer timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(250) };
        WindowItem chosen;
        Window bar;
        TextBlock counter, state, playback;
        Button stopButton;
        Recorder recorder;
        string last;
        bool saving, hotkey, excluded;
        readonly string[] qualities = { "Low","Medium","High" };
        class Owner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            public Owner(Window w) { Handle=new WindowInteropHelper(w).Handle; }
        }
        static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        Button Button(string name) { return (Button)main.FindName(name); }
        TextBlock Label(string name) { return (TextBlock)main.FindName(name); }
        static string FormatTime(TimeSpan t) { return string.Format("{0:00}:{1:00}:{2:00}",(int)t.TotalHours,t.Minutes,t.Seconds); }
        static string FormatPlayback(TimeSpan t)
        {
            return t.TotalSeconds < 60 ? t.TotalSeconds.ToString("0.000")+" 秒" : FormatTime(t);
        }
        static void Alert(string message)
        {
#if UI_CHECK
            throw new Exception(message);
#else
            MessageBox.Show(message,"轻录",MessageBoxButton.OK,MessageBoxImage.Information);
#endif
        }
        [STAThread]
        static void Main()
        {
            try
            {
                if (Environment.OSVersion.Version.Build < 19041)
                {
                    Alert("轻录需要 64 位 Windows 10 版本 2004 或更高版本，或 Windows 11。");
                    return;
                }
                Forms.Application.EnableVisualStyles();
                var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                var ui=new App();
                app.Run(ui.main);
            }
            catch (Exception ex) { Alert("无法启动轻录。\n" + ex.GetBaseException().Message); }
        }

        App()
        {
            using (var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                main=(Window)XamlReader.Load(input);
            main.MaxHeight=SystemParameters.WorkArea.Height;
            main.MaxWidth=SystemParameters.WorkArea.Width;
            var title=(Grid)main.FindName("TitleBar");
            title.MouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e) {
                if (e.ButtonState==MouseButtonState.Pressed) main.DragMove();
            };
            Button("Exit").Click+=delegate { main.Close(); };
            Button("Minimize").Click+=delegate { main.WindowState=WindowState.Minimized; };
            Button("Region").Click+=delegate { SelectRegion(); };
            Button("Fullscreen").Click+=delegate { ChooseDisplay(); };
            Button("WindowSource").Click+=delegate { SelectWindow(); };
            Button("Fixed").Click+=delegate { settings.Variable=false; Update(); };
            Button("Variable").Click+=delegate { settings.Variable=true; Update(); };
            for (int i=0; i<3; i++)
            {
                int q=i;
                Button(qualities[q]).Click+=delegate { settings.Quality=q; Update(); };
            }
            Button("Record").Click+=delegate { Start(); };
            Button("Play").Click+=delegate { Open(last); };
            Button("Open").Click+=delegate {
                try { Directory.CreateDirectory(settings.Folder); Open(settings.Folder); }
                catch (Exception e) { Alert(e.Message); }
            };
            Button("Browse").Click+=delegate {
                using (var dlg=new Forms.FolderBrowserDialog())
                {
                    dlg.Description="选择 MP4 保存文件夹";
                    dlg.SelectedPath=Directory.Exists(settings.Folder) ? settings.Folder : Path.GetDirectoryName(settings.Folder);
                    if (dlg.ShowDialog(new Owner(main))==Forms.DialogResult.OK)
                    { settings.Folder=dlg.SelectedPath; Update(); }
                }
            };
            main.Closing+=delegate(object sender,CancelEventArgs e) {
                if (recorder!=null) { e.Cancel=true; Stop(); }
                else SavePreferences();
            };
            timer.Tick+=delegate { Tick(); };
            settings.Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"轻录");
            if (!Path.IsPathRooted(settings.Folder)) settings.Folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Videos");
            try
            {
                string[] lines=File.ReadAllLines(config);
                int q;
                if (lines.Length==3 && int.TryParse(lines[0],out q) && q>=0 && q<3)
                {
                    settings.Quality=q;
                    settings.Variable=lines[1]=="1";
                    if (Path.IsPathRooted(lines[2])) settings.Folder=Path.GetFullPath(lines[2]);
                }
            }
            catch { }
            SetDisplay(Forms.Screen.PrimaryScreen);
        }

        void SavePreferences()
        {
            try { File.WriteAllLines(config,new string[]{settings.Quality.ToString(),settings.Variable ? "1" : "0",settings.Folder}); }
            catch { } // Read-only portable folders still work.
        }

        void Select(string id,bool yes)
        {
            var button=Button(id);
            button.Background=Color(yes?"#E1F6F0":"#FFFFFF");
            button.BorderBrush=Color(yes?"#27A28A":"#DDE4EB");
            button.Foreground=Color(yes?"#056A59":"#243448");
            button.FontWeight=yes ? FontWeights.SemiBold : FontWeights.Normal;
        }

        void Update()
        {
            Select("Region",chosen==null);
            Select("WindowSource",chosen!=null);
            Select("Fixed",!settings.Variable);
            Select("Variable",settings.Variable);
            for (int i=0; i<3; i++) Select(qualities[i],settings.Quality==i);
            Label("Hint").Text=settings.Variable ? "自动跳过停顿，保留的画面按 30 FPS 连续播放。" : "每秒录制 30 帧，适合游戏和视频。";
            string name;
            if (chosen!=null) name=chosen.App+"   ·   "+chosen.Title;
            else
            {
                var r=settings.Region;
                var display=Forms.Screen.FromRectangle(r);
                string screen=display.Primary ? "主显示器" : "显示器 "+display.DeviceName.Replace(@"\\.\DISPLAY","");
                name=screen+(r==settings.Display ? "全屏" : "选区")+"   ·   "+r.Width+" × "+r.Height+" px";
                if (r!=settings.Display) name+="   ·   起点 ("+r.Left+", "+r.Top+")";
            }
            Label("SourceName").Text=name;
            Label("SourceName").ToolTip=name;
            Label("Folder").Text=settings.Folder;
            Button("Browse").ToolTip=settings.Folder+"\n点击更改保存位置";
        }

        void SetDisplay(Forms.Screen display)
        {
            chosen=null;
            settings.Window=IntPtr.Zero;
            settings.Region=settings.Display=display.Bounds;
            Update();
        }

        void ChooseDisplay()
        {
            if (Forms.Screen.AllScreens.Length==1) { SetDisplay(Forms.Screen.PrimaryScreen); return; }
            var menu=new ContextMenu { FontFamily=main.FontFamily, FontSize=14 };
            foreach (Forms.Screen screen in Forms.Screen.AllScreens)
            {
                var b=screen.Bounds;
                var entry=new MenuItem { Header=(screen.Primary ? "主显示器" : "显示器 "+screen.DeviceName.Replace(@"\\.\DISPLAY",""))+
                    "    "+b.Width+" × "+b.Height,Padding=new Thickness(10,7,18,7) };
                var display=screen;
                entry.Click+=delegate { SetDisplay(display); };
                menu.Items.Add(entry);
            }
            menu.PlacementTarget=Button("Fullscreen");
            menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen=true;
        }

        void SelectWindow()
        {
            using (var dialog=new Picker())
            {
                if (dialog.ShowDialog(new Owner(main))!=Forms.DialogResult.OK || dialog.Selected==null) return;
                chosen=dialog.Selected;
                settings.Window=chosen.Handle;
                Update();
            }
        }

        void SelectRegion()
        {
            main.Hide();
            try
            {
                DwmFlush();
                using (var overlay=new Selector(chosen==null ? settings.Region : Drawing.Rectangle.Empty))
                {
                    if (overlay.ShowDialog()==Forms.DialogResult.OK)
                    {
                        chosen=null;
                        settings.Window=IntPtr.Zero;
                        settings.Display=overlay.Monitor;
                        settings.Region=overlay.Selection;
                        Update();
                    }
                }
            }
            catch (Exception e) { Alert("无法选择区域。\n"+e.Message); }
            finally { main.Show(); main.Activate(); }
        }

        void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target){ UseShellExecute=true }); }
            catch (Exception e) { Alert("无法打开文件或文件夹。\n"+e.Message); }
        }

        void Start()
        {
            if (recorder!=null) return;
            if (chosen==null && Forms.Screen.FromRectangle(settings.Region).Bounds!=settings.Display)
            { Alert("显示设置已改变，请重新选择录制范围。"); return; }
            if (chosen!=null && (!Interop.IsWindow(chosen.Handle) || Interop.IsIconic(chosen.Handle)))
            { Alert("窗口已关闭或最小化，请还原或重新选择。"); return; }
            SavePreferences();
            saving=false;
            recorder=new Recorder(settings);
            recorder.Started=delegate { main.Dispatcher.BeginInvoke(new Action(Tick)); };
            recorder.Completed=delegate(Exception e) { main.Dispatcher.BeginInvoke(new Action(delegate { Complete(e); })); };
            try
            {
                MakeBar();
                main.Hide();
                DwmFlush();
                timer.Start();
                recorder.Start();
            }
            catch (Exception e) { Complete(e); }
        }

        void MakeBar()
        {
            var bg=Color("#142A36");
            bar=new Window { Title="轻录 · 停止并保存",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                Background=bg, Width=settings.Variable ? 394 : 300,Height=60,Topmost=true,ShowActivated=false,FontFamily=main.FontFamily,
                UseLayoutRounding=true };
            var pos=SystemParameters.WorkArea;
            bar.Left=pos.Right-bar.Width-24;
            bar.Top=pos.Top+24;
            var layout=new Grid { Background=bg };
            bar.Content=layout;
            var dot=new System.Windows.Shapes.Ellipse { Width=11,Height=11,Fill=Color("#FF6069"),
                HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(17,0,0,0) };
            layout.Children.Add(dot);
            var stack=new StackPanel { HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Center,
                Margin=new Thickness(40,0,0,0) };
            counter=new TextBlock { Text="00:00:00",FontFamily=new FontFamily("Segoe UI Semibold"),FontSize=21,Foreground=Brushes.White };
            state=new TextBlock { Text="正在准备…", FontSize=11,Foreground=Color("#B5D5D4") };
            stack.Children.Add(counter);
            stack.Children.Add(state);
            layout.Children.Add(stack);
            if (settings.Variable)
            {
                stack.ToolTip="实际录制时间";
                var result=new StackPanel { HorizontalAlignment=HorizontalAlignment.Left,
                    VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(175,0,0,0) };
                var caption=new TextBlock { Text="成片时长", FontSize=11, Foreground=Color("#B5D5D4") };
                playback=new TextBlock { Text="0.000 秒", FontSize=15, FontWeight=FontWeights.SemiBold,
                    Foreground=Color("#73F1D4"), Margin=new Thickness(0,0,0,3) };
                result.Children.Add(playback);
                result.Children.Add(caption);
                layout.Children.Add(result);
            }
            stopButton=new Button { Content="■   停止保存", Style=(Style)main.FindResource(typeof(Button)), FontSize=14,
                Foreground=Brushes.White,Background=Color("#E7454D"),BorderThickness=new Thickness(0),
                HorizontalAlignment=HorizontalAlignment.Right, Width=112, Height=38, Margin=new Thickness(0,0,11,0) };
            layout.Children.Add(stopButton);
            stopButton.Click+=delegate { Stop(); };
            layout.MouseLeftButtonDown+=delegate(object o, MouseButtonEventArgs e) {
                if (e.ButtonState==MouseButtonState.Pressed) bar.DragMove();
            };
            bar.Closing+=delegate(object sender,CancelEventArgs e) {
                if (recorder!=null) { e.Cancel=true; Stop(); }
            };
            bar.SourceInitialized+=delegate {
                IntPtr h=new WindowInteropHelper(bar).Handle;
                excluded=Interop.SetWindowDisplayAffinity(h,0x11);
                hotkey=RegisterHotKey(h,72,0x4006,0x78);
                HwndSource.FromHwnd(h).AddHook(HotKey);
            };
            bar.Show();
        }
        IntPtr HotKey(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled)
        {
            if (message==0x312 && w.ToInt32()==72) { Stop(); handled=true; }
            return IntPtr.Zero;
        }
        void Tick()
        {
            if (recorder==null || saving) return;
            counter.Text=FormatTime(recorder.Elapsed);
            if (settings.Variable) playback.Text=FormatPlayback(recorder.Playback);
            if (recorder.Elapsed==TimeSpan.Zero) return;
            state.Text= !excluded && chosen==null ? "请将浮条移出选区" :
                chosen!=null && Interop.IsIconic(chosen.Handle) ? "窗口已最小化，请还原" :
                hotkey ? "录制中 · Ctrl+Shift+F9" : "录制中 · 拖动可移动";
        }
        void Stop()
        {
            if (recorder==null || saving) return;
            saving=true;
            recorder.Stop();
            state.Text="正在保存…";
            stopButton.IsEnabled=false;
        }
        void Complete(Exception e)
        {
            var done=recorder;
            recorder=null;
            timer.Stop();
            if (bar!=null)
            {
                if (hotkey) UnregisterHotKey(new WindowInteropHelper(bar).Handle,72);
                bar.Close();
                bar=null;
            }
            main.Show();
            main.Activate();
            if (e!=null)
            {
                string reason=e is DllNotFoundException ? "缺少 Windows 媒体组件。请确认系统已启用媒体功能包。" : e.Message;
                Alert("录制未完成。\n"+reason+"\n错误代码 0x"+e.HResult.ToString("X8"));
                return;
            }
            if (done.Output==null) return;
            last=done.Output;
            Label("Status").Text=done.SourceClosed ? "来源已关闭 · 已保存" : "已保存录屏";
            if (settings.Variable) Label("Status").Text+=" · "+done.Frames+" 帧";
            Label("Time").Text=FormatPlayback(done.Playback);
            Label("Time").ToolTip="成片时长";
            Label("FormatBadge").Text="实录 "+FormatTime(done.Elapsed);
            Label("Info").Visibility=Visibility.Collapsed;
            Button("Play").Visibility=Visibility.Visible;
            Button("Play").ToolTip=last;
            Label("Status").ToolTip=last+"\n"+done.Width+" × "+done.Height+"   ·   "+done.Frames+" 帧";
        }
    }
}
