using Latte.Modules;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

internal static class InputSmoke
{
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    internal static void Run()
    {
        var app=new Application();var text=new TextBlock{Text="Press F, then middle-click this window.",Margin=new Thickness(25),FontSize=20,TextWrapping=TextWrapping.Wrap};
        var window=new Window{Title="Latte input event test",Width=540,Height=230,Content=text,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        var handle=new WindowInteropHelper(window).EnsureHandle();
        using var input=new InputEdges(()=>GetForegroundWindow()==handle);input.Configure(new[]{70,4});input.Start();
        int keys=0,mouse=0,poll=0;bool previous=false;var clock=System.Diagnostics.Stopwatch.StartNew();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        timer.Tick+=(_,_)=>
        {
            input.BeginFrame();if(input.Pressed(70))keys++;if(input.Pressed(4))mouse++;
            bool down=(GetAsyncKeyState(70)&0x8000)!=0;if(down&&!previous)poll++;previous=down;
            text.Text=$"F events: {keys}\nMiddle-click events: {mouse}\nPolling F edges: {poll}\nPress F, then middle-click here.";
            if(keys>0&&mouse>0||clock.Elapsed.TotalSeconds>30)
            {
                timer.Stop();Console.WriteLine($"INPUT RESULT: keyboardEvents={keys}, mouseEvents={mouse}, pollingEdges={poll}");
                Environment.ExitCode=keys>0&&mouse>0?0:2;app.Shutdown();
            }
        };
        window.Loaded+=(_,_)=>timer.Start();app.Run(window);timer.Stop();
    }
}
