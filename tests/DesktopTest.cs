using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PadDesk
{
    internal static class DesktopTest
    {
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h,int cmd);
        delegate bool EnumProc(IntPtr h,IntPtr data);
        [DllImport("user32")] static extern bool EnumWindows(EnumProc callback,IntPtr p);
        sealed class Surface : Form
        {
            public int Down,Up,Double,RightDown,Wheel;
            public bool Dragged;
            protected override void WndProc(ref Message m)
            {
                switch(m.Msg)
                {
                    case 0x201: Down++; break;
                    case 0x202: Up++; break;
                    case 0x203: Double++; break;
                    case 0x204: RightDown++; break;
                    case 0x20a: Wheel++; break;
                    case 0x200: if((m.WParam.ToInt64()&1)!=0) Dragged=true; break;
                }
                base.WndProc(ref m);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e); TextRenderer.DrawText(e.Graphics,"手柄桌面 · 全屏窗口验证\r\n完成后自动回到之前的窗口",Font,ClientRectangle,
                    Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            }
        }
        static void Pump(int ms)
        {
            var sw=Stopwatch.StartNew();
            do { Application.DoEvents(); Thread.Sleep(5); } while(sw.ElapsedMilliseconds<ms);
        }
        public static void RunFixture()
        {
            using (var window=new Form { Text="手柄桌面 · 窗口切换验证", FormBorderStyle=FormBorderStyle.None,
                StartPosition=FormStartPosition.Manual,Bounds=Screen.FromPoint(Cursor.Position).Bounds,BackColor=Color.FromArgb(26,47,59) })
            using (var timeout=new System.Windows.Forms.Timer { Interval=12000 })
            {
                window.Controls.Add(new Label { Dock=DockStyle.Fill,ForeColor=Color.White,Font=new Font("Microsoft YaHei UI",20),
                    TextAlign=ContentAlignment.MiddleCenter,Text="手柄桌面 · 正在验证返回游戏" });
                timeout.Tick+=delegate { window.Close(); }; timeout.Start();
                window.Shown+=delegate { ShowWindowAsync(window.Handle,5); SetForegroundWindow(window.Handle); };
                Application.Run(window);
            }
        }
        static void ExternalReturn(WindowsDesktop native)
        {
            var start=new ProcessStartInfo(Application.ExecutablePath,"--window-fixture"){ UseShellExecute=false,CreateNoWindow=true };
            using (var child=Process.Start(start))
            {
                try
                {
                    IntPtr h=IntPtr.Zero;
                    for(int i=0;i<45;i++)
                    {
                        child.Refresh(); h=child.MainWindowHandle;
                        if(h!=IntPtr.Zero && WindowsDesktop.GetForegroundWindow()==h) break;
                        Pump(55);
                    }
                    Tests.Assert(h!=IntPtr.Zero && WindowsDesktop.GetForegroundWindow()==h,"external test game must be foreground");
                    native.EnterDesktop(); Pump(500);
                    Tests.Assert(WindowsDesktop.GetForegroundWindow()!=h,"leave external game");
                    var result=native.BeginReturn();
                    for(int i=0;i<30 && result==ReturnResult.Pending;i++){Pump(35);result=native.CheckReturn();}
                    Tests.Assert(result==ReturnResult.Done && WindowsDesktop.GetForegroundWindow()==h,"restore external process after desktop");
                    Console.WriteLine("PASS return to a fullscreen window in a separate process");
                }
                finally { if(!child.HasExited) child.CloseMainWindow(); }
            }
        }
        public static void Run()
        {
            Application.EnableVisualStyles();
            var previous=WindowsDesktop.GetForegroundWindow(); var cursor=Cursor.Position;
            var screen=Screen.FromPoint(cursor);
            var others=new List<IntPtr>(); bool showDesktopSent=false;
            EnumWindows(delegate(IntPtr h,IntPtr p){ if(IsWindowVisible(h)&&!IsIconic(h)) others.Add(h); return true; },IntPtr.Zero);
            using(var f=new Surface {FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
                    Bounds=screen.Bounds, BackColor=Color.FromArgb(26,47,59),Font=new Font("Microsoft YaHei UI",24)})
            using(var overlay=new OverlayForm())
            {
                var native=new WindowsDesktop(new Preferences(),overlay,Stopwatch.StartNew(),delegate{},Console.WriteLine,delegate { throw new Exception("power forbidden"); });
                try
                {
                    f.Show(); ShowWindowAsync(f.Handle,5);
                    SetWindowPos(f.Handle,new IntPtr(-1),0,0,0,0,0x43);
                    f.Activate(); Pump(250);
                    var point=new Point(screen.Bounds.Left+screen.Bounds.Width/2,screen.Bounds.Top+screen.Bounds.Height/2);
                    Cursor.Position=point; Pump(80);
                    IntPtr hit=WindowFromPoint(point);
                    Tests.Assert(hit==f.Handle,"test surface must own pointer; surface="+f.Handle+" hit="+hit+" bounds="+f.Bounds+" point="+point+" cursor="+Cursor.Position);
                    if(WindowsDesktop.GetForegroundWindow()!=f.Handle)
                    {
                        native.MouseButton(true,true); native.MouseButton(true,false); Pump(SystemInformation.DoubleClickTime+80);
                        f.Down=f.Up=0;
                    }
                    SetWindowPos(f.Handle,new IntPtr(-2),0,0,0,0,0x13); Pump(80);
                    Tests.Assert(WindowsDesktop.GetForegroundWindow()==f.Handle && WindowFromPoint(point)==f.Handle,"test window must own focus and pointer");
                    native.MouseButton(true,true); Pump(30); native.Move(18,8); Pump(40); native.MouseButton(true,false);
                    native.MouseButton(false,true); native.MouseButton(false,false); native.Scroll(1); Pump(80);
                    Tests.Assert(f.Down==1 && f.Up==1 && f.RightDown==1 && f.Dragged && f.Wheel>0,"real single click/right click/drag/wheel");
                    Pump(SystemInformation.DoubleClickTime+30);
                    native.DoubleClick(); Pump(100); Tests.Assert(f.Double==1 && f.Up==3,"Windows received one double click");
                    Console.WriteLine("PASS Windows WM_MOUSE events, including one double click, dragging and wheel");
                    overlay.ShowPage(screen,Page.Menu,2,0); Pump(100);
                    Tests.Assert(screen.WorkingArea.Contains(overlay.Bounds) && WindowsDesktop.GetForegroundWindow()==f.Handle,"menu bounds and no focus theft");
                    overlay.ShowPage(screen,Page.Closed,0,0);
                    native.EnterDesktop(); showDesktopSent=true; Pump(560);
                    Tests.Assert(WindowsDesktop.GetForegroundWindow()!=f.Handle,"show desktop");
                    var result=native.BeginReturn();
                    for(int i=0;i<30 && result==ReturnResult.Pending;i++){Pump(35);result=native.CheckReturn();}
                    Tests.Assert(result==ReturnResult.Done && WindowsDesktop.GetForegroundWindow()==f.Handle,"restore fullscreen window");
                    Console.WriteLine("PASS fullscreen -> desktop -> same fullscreen HWND");
                    native.ChooseWindow(); Pump(650);
                    Tests.Assert(WindowsDesktop.GetForegroundWindow()!=f.Handle,"Windows task view opened");
                    native.Key(ActionKey.Escape); Pump(360);
                    Console.WriteLine("PASS Windows task view opens; overlay stays on display without taking focus");
                    ExternalReturn(native);
                }
                finally
                {
                    native.Release(); f.Close();
                    if(showDesktopSent) foreach(var h in others) if(IsIconic(h)) ShowWindowAsync(h,4);
                    Cursor.Position=cursor; if(previous!=IntPtr.Zero) SetForegroundWindow(previous);
                }
            }
        }
    }
}
