using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace QingLu
{
    class UiCheck
    {
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                if (args.Length>0)
                {
                    var binary=System.Reflection.Assembly.LoadFile(Path.GetFullPath(args[0]));
                    var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(750) };
                    bool shown=false;
                    timer.Tick+=delegate {
                        timer.Stop();
                        var window=Application.Current.MainWindow;
                        shown=window.IsVisible && window.FindName("Record")!=null;
                        Console.WriteLine("Production UI visible: "+shown);
                        window.Close();
                    };
                    timer.Start();
                    binary.EntryPoint.Invoke(null,null);
                    return shown ? 0 : 1;
                }
                Forms.Application.EnableVisualStyles();
                var application = new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                App.Check(application);
                return 0;
            }
            catch(Exception e) { Console.WriteLine(e); return 1; }
        }
    }

    internal sealed partial class App
    {
        static void Shot(Window window,string file)
        {
            window.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream=File.Create("build\\"+file+".png")) encoder.Save(stream);
        }
        static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }

        static void Mouse(Selector dialog, string name, int x, int y)
        {
            var method=typeof(Selector).GetMethod("OnMouse"+name,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            method.Invoke(dialog,new object[]{ new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,x,y,0) });
        }
        static void VerifySelection()
        {
            using (var dialog=new Selector(Drawing.Rectangle.Empty))
            {
                foreach(var monitor in Forms.Screen.AllScreens)
                {
                    var p=monitor.Bounds.Location;
                    int x=p.X-Forms.SystemInformation.VirtualScreen.Left+40;
                    int y=p.Y-Forms.SystemInformation.VirtualScreen.Top+40;
                    Mouse(dialog,"Down",x,y);
                    Mouse(dialog,"Move",x+320,y+160);
                    Mouse(dialog,"Up",x+320,y+160);
                    Mouse(dialog,"Down",x+320,y+160);
                    Mouse(dialog,"Move",x+342,y+186);
                    Mouse(dialog,"Up",x+342,y+186);
                    Mouse(dialog,"Down",x+65,y+65);
                    Mouse(dialog,"Move",x+80,y+91);
                    Mouse(dialog,"Up",x+80,y+91);
                    Console.WriteLine("Monitor: {0}, selection: {1}",dialog.Monitor,dialog.Selection);
                    if (dialog.Monitor!=monitor.Bounds || dialog.Selection!=new Drawing.Rectangle(p.X+55,p.Y+66,342,186)) throw new Exception("Selection mismatch");
                }
            }
            using (var picker=new Picker())
            {
                if (picker.Selected==null || !Interop.IsWindow(picker.Selected.Handle)) throw new Exception("Window enumeration failed");
            }
        }
        public static void Check(Application app)
        {
            var ui=new App();
            VerifySelection();
            var card=new Forms.Form { ShowInTaskbar=false, FormBorderStyle=Forms.FormBorderStyle.None,
                BackColor=Drawing.Color.Lime,TopMost=true,StartPosition=Forms.FormStartPosition.Manual };
            var bounds=Forms.Screen.PrimaryScreen.Bounds;
            card.Bounds=new Drawing.Rectangle(bounds.Right-760,bounds.Top,760,480);
            var check=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(400) };
            int step=0, ticks=0;
            check.Tick+=delegate {
                if (++ticks>30) throw new TimeoutException("UI timeout");
                if (step==0)
                {
                    ui.settings.Folder=Path.GetFullPath("build\\UI");
                    Click(ui.Button("Fixed"));
                    Click(ui.Button("Medium"));
                    Shot(ui.main,"main");
                    card.Show();
                    step++;
                }
                else if (step==1)
                {
                    Click(ui.Button("Variable"));
                    Click(ui.Button("High"));
                    Shot(ui.main,"change");
                    ui.settings.Region=new Drawing.Rectangle(card.Left+20,card.Top+10,720,440);
                    ui.Update();
                    Click(ui.Button("Record"));
                    step++;
                }
                else if (step==2 && ui.recorder.Elapsed.TotalSeconds>0.5)
                {
                    Console.WriteLine("Excluded: {0}, hotkey: {1}",ui.excluded,ui.hotkey);
                    Shot(ui.bar,"bar");
                    card.BackColor=Drawing.Color.Blue;
                    step++;
                }
                else if (step==3 && ui.recorder.Elapsed.TotalSeconds>2)
                {
                    Click(ui.stopButton);
                    step++;
                }
                else if (step==4 && ui.recorder==null)
                {
                    Console.WriteLine("Saved: "+ui.last);
                    if (!File.Exists(ui.last)) throw new Exception("Save failed");
                    if (ui.Label("Time").Text!=FormatPlayback(TimeSpan.FromTicks(Mp4.TicksAt(2)))) throw new Exception("Unexpected clip duration: "+ui.Label("Time").Text);
                    Shot(ui.main,"saved");
                    check.Stop();
                    card.Close();
                    ui.main.Close();
                }
            };
            check.Start();
            app.Run(ui.main);
        }
    }
}
