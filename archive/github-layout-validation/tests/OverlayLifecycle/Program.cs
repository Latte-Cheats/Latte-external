using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

// Simulated game window. This is a test harness, not Roblox.
internal static class Program
{
    delegate bool EnumProc(IntPtr h,IntPtr p);
    [DllImport("user32.dll")]static extern bool EnumWindows(EnumProc proc,IntPtr p);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint process);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,StringBuilder text,int count);
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool AttachThreadInput(uint from,uint to,bool attach);
    static void Focus(Form window)
    {
        var current=GetCurrentThreadId();var front=GetWindowThreadProcessId(GetForegroundWindow(),out _);
        bool attached=current!=front&&AttachThreadInput(current,front,true);
        try{window.Activate();SetForegroundWindow(window.Handle);}
        finally{if(attached)AttachThreadInput(current,front,false);}
    }
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Rect rect);
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr h,out Rect rect);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr h,ref Point point);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr h,int index);
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int Left,Top,Right,Bottom;}
    static IntPtr Find(int pid)
    {
        IntPtr result=IntPtr.Zero;EnumWindows((h,_)=>{GetWindowThreadProcessId(h,out var id);var title=new StringBuilder(256);GetWindowText(h,title,256);if(id==pid&&title.ToString()=="Latte External"){result=h;return false;}return true;},IntPtr.Zero);return result;
    }
    static void Check(bool pass,string message){if(!pass)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    static async Task Wait(Func<bool> predicate,string name){for(int i=0;i<30;i++){if(predicate()){Console.WriteLine("PASS: "+name);return;}await Task.Delay(100);}throw new Exception(name);}
    [STAThread]static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();var context=new ApplicationContext();Process? latte=null;var timer=new System.Windows.Forms.Timer{Interval=100};timer.Tick+=async(_,_)=>
        {
            timer.Stop();Form? game=null,other=null;
            try
            {
                Console.WriteLine("Simulated process name: "+Process.GetCurrentProcess().ProcessName);
                latte=Process.Start(new ProcessStartInfo(args[0],"--diagnostics"){UseShellExecute=false});if(latte==null)throw new Exception("Could not launch Latte");
                await Task.Delay(1500);var overlay=Find(latte.Id);Check(overlay!=IntPtr.Zero,"overlay handle created while waiting");Check(!IsWindowVisible(overlay),"no visible menu without Roblox window");var style=GetWindowLongPtr(overlay,-20).ToInt64();Check((style&0x80)!=0&&(style&0x40000)==0,"overlay excluded from taskbar and Alt+Tab");
                game=new Form{Text="Simulated Roblox — overlay lifecycle test",Width=1100,Height=720,StartPosition=FormStartPosition.CenterScreen,BackColor=System.Drawing.Color.FromArgb(35,40,48)};game.Show();Focus(game);
                Console.WriteLine($"Game handle: {game.Handle}; foreground: {GetForegroundWindow()}");
                await Wait(()=>IsWindowVisible(overlay),"overlay appears after game detection");await Task.Delay(1800);
                game.Location=new Point(game.Left+18,game.Top+12);game.Size=new Size(1000,650);await Task.Delay(400);GetWindowRect(overlay,out var r);GetClientRect(game.Handle,out var c);var p=new Point();ClientToScreen(game.Handle,ref p);double dpi=GetDpiForWindow(game.Handle)/96.0;double fit=Math.Min(1,Math.Min((c.Right-24)/(1100*dpi),(c.Bottom-24)/(644*dpi)));int expectedW=(int)Math.Round(1100*dpi*fit),expectedH=(int)Math.Round(644*dpi*fit);Check(Math.Abs(r.Left-(p.X+(c.Right-expectedW)/2))<=2&&Math.Abs(r.Top-(p.Y+(c.Bottom-expectedH)/2))<=2&&Math.Abs((r.Right-r.Left)-expectedW)<=2&&Math.Abs((r.Bottom-r.Top)-expectedH)<=2,"compact overlay stays centered and follows game size");
                PostMessage(overlay,0x0312,new IntPtr(71),IntPtr.Zero);await Wait(()=>!IsWindowVisible(overlay),"Delete handler hides menu");PostMessage(overlay,0x0312,new IntPtr(71),IntPtr.Zero);await Wait(()=>IsWindowVisible(overlay),"Delete handler restores menu");
                other=new Form{Text="Other application test window",Width=400,Height=250,StartPosition=FormStartPosition.CenterScreen};other.Show();Focus(other);await Wait(()=>!IsWindowVisible(overlay),"overlay hides when another window gains focus");other.Hide();Focus(game);await Wait(()=>IsWindowVisible(overlay),"overlay returns when game regains focus");
                game.WindowState=FormWindowState.Minimized;await Wait(()=>!IsWindowVisible(overlay),"overlay hides when game is minimized");game.WindowState=FormWindowState.Normal;Focus(game);await Wait(()=>IsWindowVisible(overlay),"overlay restores with game");
                game.Close();await Wait(()=>!IsWindowVisible(overlay),"overlay hides after game closes");Console.WriteLine("Lifecycle integration test passed using simulated Roblox-named process.");
            }
            catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}
            finally{other?.Dispose();game?.Dispose();if(latte!=null&&!latte.HasExited){latte.Kill();latte.WaitForExit();}latte?.Dispose();context.ExitThread();}
        };timer.Start();Application.Run(context);
    }
}
