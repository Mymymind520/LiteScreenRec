using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace QingLu
{
    // A single physical-pixel canvas also handles monitors to the left of
    // the primary one. The snapshot is held in memory only while selecting.
    internal sealed class Selector : Form
    {
        readonly Rectangle desktop = SystemInformation.VirtualScreen;
        readonly Bitmap snapshot;
        readonly Rectangle[] actions = new Rectangle[3];
        readonly Color accent = Color.FromArgb(26,217,178);
        readonly Font label;
        Rectangle rect, screen, before;
        Point anchor;
        const int LeftEdge=1, RightEdge=2, TopEdge=4, BottomEdge=8, MoveBox=16, DrawBox=32;
        int drag;
        int unit;
        bool Valid { get { return rect.Width >= 64 && rect.Height >= 64; } }
        public Rectangle Selection { get { return ToDesktop(rect); } }
        public Rectangle Monitor { get { return ToDesktop(screen); } }

        public Selector(Rectangle previous)
        {
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            KeyPreview = true;
            TopMost = true;
            DoubleBuffered = true;
            Cursor = Cursors.Cross;
            Bounds = desktop;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) unit = Math.Max(1,(int)Math.Round(g.DpiX/96f));
            label = new Font("Microsoft YaHei UI",14*unit,FontStyle.Regular,GraphicsUnit.Pixel);
            snapshot = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppRgb);
#if UI_CHECK
            using (var g = Graphics.FromImage(snapshot)) g.Clear(Color.LightGray);
#else
            using (var g = Graphics.FromImage(snapshot))
                g.CopyFromScreen(desktop.Location,Point.Empty,desktop.Size,CopyPixelOperation.SourceCopy);
#endif
            if (!previous.IsEmpty)
            {
                var bounds = Screen.FromRectangle(previous).Bounds;
                if (bounds.Contains(previous) && bounds != previous)
                {
                    screen = ToLocal(bounds);
                    rect = ToLocal(previous);
                    LayoutActions();
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (snapshot != null) snapshot.Dispose(); if (label != null) label.Dispose(); }
            base.Dispose(disposing);
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Bounds=desktop; Activate(); }

        Rectangle ToDesktop(Rectangle r) { r.Offset(desktop.Location); return r; }
        Rectangle ToLocal(Rectangle r) { r.Offset(-desktop.Left,-desktop.Top); return r; }
        Rectangle ScreenAt(Point p)
        {
            return ToLocal(Screen.FromPoint(new Point(desktop.Left+p.X,desktop.Top+p.Y)).Bounds);
        }
        static int Limit(int n, int min, int max) { return Math.Max(min, Math.Min(n,max)); }
        int Hit(Point p)
        {
            if (rect.IsEmpty) return 0;
            int pad = 7*unit;
            if (!Rectangle.Inflate(rect,pad,pad).Contains(p)) return 0;
            int edge = 0;
            if (Math.Abs(p.X-rect.Left)<=pad) edge |= LeftEdge;
            else if (Math.Abs(p.X-rect.Right)<=pad) edge |= RightEdge;
            if (Math.Abs(p.Y-rect.Top)<=pad) edge |= TopEdge;
            else if (Math.Abs(p.Y-rect.Bottom)<=pad) edge |= BottomEdge;
            return edge==0 ? MoveBox : edge;
        }
        int ActionAt(Point p)
        {
            if (Valid && drag==0) for (int i=0; i<actions.Length; i++) if (actions[i].Contains(p)) return i;
            return -1;
        }
        void LayoutActions()
        {
            int w=76*unit,h=36*unit;
            int x=Limit(rect.Right-w*3,screen.Left,screen.Right-w*3);
            int y=rect.Bottom+12*unit;
            if (y+h>screen.Bottom) y = rect.Top-h-12*unit;
            if (y<screen.Top) y = Math.Min(rect.Bottom-h-14*unit,screen.Bottom-h);
            for (int i=0; i<3; i++) actions[i] = new Rectangle(x+i*w,y,w,h);
        }
        void AcceptSelection()
        {
            if (!Valid) return;
            DialogResult=DialogResult.OK;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button==MouseButtons.Right) { DialogResult=DialogResult.Cancel; return; }
            if (e.Button!=MouseButtons.Left) return;
            switch (ActionAt(e.Location))
            {
                case 0: rect=Rectangle.Empty; Invalidate(); return;
                case 1: DialogResult=DialogResult.Cancel; return;
                case 2: AcceptSelection(); return;
            }
            drag=Hit(e.Location);
            if (drag==MoveBox && e.Clicks==2) { AcceptSelection(); return; }
            if (drag==0)
            {
                drag=DrawBox;
                screen=ScreenAt(e.Location);
                rect=Rectangle.Empty;
            }
            Capture=true;
            anchor=e.Location;
            before=rect;
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (drag==0)
            {
                int hit=Hit(e.Location);
                Cursor = ActionAt(e.Location)>=0 ? Cursors.Hand :
                    hit==MoveBox ? Cursors.SizeAll : hit==0 ? Cursors.Cross :
                    hit==1 || hit==2 ? Cursors.SizeWE : hit==4 || hit==8 ? Cursors.SizeNS :
                    hit==5 || hit==10 ? Cursors.SizeNWSE : Cursors.SizeNESW;
                return;
            }
            int x=Limit(e.X,screen.Left,screen.Right),y=Limit(e.Y,screen.Top,screen.Bottom);
            if (drag==DrawBox)
                rect=Rectangle.FromLTRB(Math.Min(x,anchor.X),Math.Min(y,anchor.Y),Math.Max(x,anchor.X),Math.Max(y,anchor.Y));
            else if (drag==MoveBox)
                rect.Location=new Point(Limit(before.Left+e.X-anchor.X,screen.Left,screen.Right-before.Width),
                                        Limit(before.Top+e.Y-anchor.Y,screen.Top,screen.Bottom-before.Height));
            else
            {
                int l=before.Left,r=before.Right,t=before.Top,b=before.Bottom;
                if ((drag&LeftEdge)!=0) l=Math.Min(r-64,x);
                if ((drag&RightEdge)!=0) r=Math.Max(l+64,x);
                if ((drag&TopEdge)!=0) t=Math.Min(b-64,y);
                if ((drag&BottomEdge)!=0) b=Math.Max(t+64,y);
                rect=Rectangle.FromLTRB(l,t,r,b);
            }
            rect.Width &= ~1; rect.Height &= ~1;
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (drag==0) return;
            drag=0;
            Capture=false;
            if (!Valid) rect=Rectangle.Empty;
            else LayoutActions();
            Invalidate();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode==Keys.Escape) { DialogResult=DialogResult.Cancel; return; }
            if (e.KeyCode==Keys.Enter) { AcceptSelection(); return; }
            if (!Valid || drag!=0) return;
            int dx=e.KeyCode==Keys.Left ? -1 : e.KeyCode==Keys.Right ? 1 : 0;
            int dy=e.KeyCode==Keys.Up ? -1 : e.KeyCode==Keys.Down ? 1 : 0;
            if (e.Shift)
            {
                rect.Width=Limit(rect.Width+dx*2,64,(screen.Right-rect.Left)&~1);
                rect.Height=Limit(rect.Height+dy*2,64,(screen.Bottom-rect.Top)&~1);
            }
            else
            {
                rect.X=Limit(rect.X+dx,screen.Left,screen.Right-rect.Width);
                rect.Y=Limit(rect.Y+dy,screen.Top,screen.Bottom-rect.Height);
            }
            LayoutActions();
            Invalidate();
        }

        void PaintTag(Graphics g, Rectangle r, string text, bool confirm)
        {
            using (var brush=new SolidBrush(confirm ? Color.FromArgb(5,130,111) : Color.FromArgb(26,40,56)))
                g.FillRectangle(brush,r);
            TextRenderer.DrawText(g,text,label,r,Color.White,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPrefix);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.DrawImageUnscaled(snapshot,0,0);
            using (var shade=new SolidBrush(Color.FromArgb(118,6,16,30)))
            using (var dim=new Region(ClientRectangle))
            {
                dim.Exclude(rect);
                g.FillRegion(shade,dim);
            }
            if (rect.Width==0 || rect.Height==0)
            {
                foreach (Screen s in Screen.AllScreens)
                {
                    Rectangle mon=ToLocal(s.Bounds);
                    PaintTag(g,new Rectangle(mon.Left+mon.Width/2-205*unit,mon.Top+52*unit,410*unit,42*unit),
                        "拖动框选录制区域  ·  可调整边框  ·  Esc 取消",false);
                }
                return;
            }
            using (var pen=new Pen(accent,2*unit))
                g.DrawRectangle(pen,rect);
            if (drag==0 && Valid)
            {
                foreach (int x in new int[]{rect.Left,rect.Left+rect.Width/2,rect.Right})
                foreach (int y in new int[]{rect.Top,rect.Top+rect.Height/2,rect.Bottom})
                    if (x==rect.Left || x==rect.Right || y==rect.Top || y==rect.Bottom)
                        g.FillRectangle(Brushes.White,x-4*unit,y-4*unit,8*unit,8*unit);
                PaintTag(g,actions[0],"重选",false);
                PaintTag(g,actions[1],"取消",false);
                PaintTag(g,actions[2],"完成",true);
            }
            int top=rect.Top-44*unit;
            if (top<screen.Top) top=rect.Top+10*unit;
            int left=Limit(rect.Left,screen.Left,screen.Right-152*unit);
            PaintTag(g,new Rectangle(left,top,152*unit,32*unit),Valid ? rect.Width+" × "+rect.Height+" px" : "最小 64 × 64",false);
        }
    }

    internal sealed class WindowItem
    {
        public IntPtr Handle;
        public string Title;
        public string App;
        public override string ToString() { return Title; }
    }

    internal sealed class Picker : Form
    {
        delegate bool EnumProc(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder name,int limit);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attr,out int value,int size);
        readonly ListBox list = new ListBox();
        readonly TextBox search = new TextBox();
        readonly List<WindowItem> items = new List<WindowItem>();
        readonly Button select;
        readonly Font small;
        public WindowItem Selected { get { return list.SelectedItem as WindowItem; } }

        public Picker()
        {
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96,96);
            Font=new Font("Microsoft YaHei UI",10);
            small=new Font(Font.FontFamily,9);
            Text="选择应用窗口";
            BackColor=Color.FromArgb(246,248,251);
            ClientSize=new Size(480,460);
            FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            MaximizeBox=MinimizeBox=false;
            Controls.Add(new Label { Text="搜索", Location=new Point(18,19), AutoSize=true });
            search.SetBounds(65,16,321,28);
            Controls.Add(search);
            var reload=AddButton("刷新",395,13,68,false);
            list.SetBounds(18,55,445,337);
            list.DrawMode=DrawMode.OwnerDrawFixed;
            list.ItemHeight=55;
            list.IntegralHeight=false;
            list.BorderStyle=BorderStyle.None;
            list.DrawItem+=Draw;
            Controls.Add(list);
            var cancel=AddButton("取消",268,408,90,false);
            cancel.DialogResult=DialogResult.Cancel;
            CancelButton=cancel;
            select=AddButton("选择窗口",366,408,97,true);
            select.DialogResult=DialogResult.OK;
            AcceptButton=select;
            list.DoubleClick+=delegate { if (Selected!=null) DialogResult=DialogResult.OK; };
            reload.Click+=delegate { LoadWindows(); };
            search.TextChanged+=delegate { Filter(); };
            LoadWindows();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && small!=null) small.Dispose();
            base.Dispose(disposing);
        }
        Button AddButton(string text,int x,int y,int width,bool primary)
        {
            var button=new Button { Text=text, FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,
                BackColor=primary ? Color.FromArgb(9,125,106) : Color.White, ForeColor=primary ? Color.White : Color.FromArgb(30,51,68) };
            button.FlatAppearance.BorderSize=0;
            button.SetBounds(x,y,width,34);
            Controls.Add(button);
            return button;
        }
        void Draw(object sender,DrawItemEventArgs e)
        {
            if (e.Index<0) return;
            WindowItem item=(WindowItem)list.Items[e.Index];
            bool active=(e.State&DrawItemState.Selected)!=0;
            using (var b=new SolidBrush(active ? Color.FromArgb(219,245,238) : Color.White))
                e.Graphics.FillRectangle(b,e.Bounds);
            var r=Rectangle.Inflate(e.Bounds,-10,-4);
            r.Height/=2;
            var flags=TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine;
            TextRenderer.DrawText(e.Graphics,item.Title,Font,r,Color.FromArgb(22,45,59),flags);
            r.Y+=r.Height;
            TextRenderer.DrawText(e.Graphics,item.App,small,r,Color.FromArgb(91,114,132),flags);
        }
        void Filter()
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var w in items)
                if ((w.Title+"\n"+w.App).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0) list.Items.Add(w);
            select.Enabled=list.Items.Count>0;
            if (select.Enabled) list.SelectedIndex=0;
            list.EndUpdate();
        }
        void LoadWindows()
        {
            items.Clear();
            int own=Process.GetCurrentProcess().Id;
            EnumWindows(delegate(IntPtr h,IntPtr ignored) {
                int pid,cloak;
                GetWindowThreadProcessId(h,out pid);
                if (pid==own || !IsWindowVisible(h) || Interop.IsIconic(h) || (GetWindowLong(h,-20)&0x80)!=0 ||
                    (DwmGetWindowAttribute(h,14,out cloak,4)==0 && cloak!=0)) return true;
                var title=new StringBuilder(512);
                if (GetWindowText(h,title,title.Capacity)<=0) return true;
                string app="PID "+pid;
                try { using (var process=Process.GetProcessById(pid)) app=process.ProcessName; } catch { }
                if (title.ToString()!="Program Manager")
                    items.Add(new WindowItem { Handle=h,Title=title.ToString(),App=app });
                return true;
            },IntPtr.Zero);
            Filter();
        }
    }
}
