using Latte.Modules;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

internal static class HiddenInputSmoke
{
    internal static void Run()
    {
        var app=new Application();var text=new TextBlock{Margin=new Thickness(20),FontSize=20};
        var game=new Window{Title="Latte hidden-menu input check",Width=600,Height=220,Content=text,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        var handle=new WindowInteropHelper(game).EnsureHandle();
        using var module=new GameplayModule();module.Initialize(new(new(ControlCatalog.Normalize(new Dictionary<string,string>())),"Input check",CancellationToken.None,Console.WriteLine));
        void Field(string key,object value)=>typeof(GameplayModule).GetField(key,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(module,value);
        Field("inputTarget",handle.ToInt64());Field("visible",true);
        var input=(InputEdges)typeof(GameplayModule).GetField("input",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(module)!;
        var pressed=typeof(GameplayModule).GetMethod("Pressed",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var button=new Button{Content="Hide test menu",Margin=new Thickness(20)};
        var menu=new Window{Title="Latte test menu",Width=240,Height=120,Content=button,Topmost=true,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        bool hidden=false;int edges=0;var clock=System.Diagnostics.Stopwatch.StartNew();
        button.Click+=(_,_)=>{hidden=true;menu.Hide();game.Activate();};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        timer.Tick+=(_,_)=>
        {
            input.BeginFrame();if((bool)pressed.Invoke(module,new object[]{"F"})!)edges++;
            text.Text=$"Test menu hidden: {hidden}\nFlight-key edges: {edges}\nAfter hiding the test menu, press F three times.";
            if(edges>=3||clock.Elapsed.TotalSeconds>40)
            {
                timer.Stop();Console.WriteLine($"HIDDEN INPUT: captureRunning={input.Running}, menuHidden={hidden&&!menu.IsVisible}, keyEdges={edges}");
                Environment.ExitCode=hidden&&edges==3?0:2;menu.Close();app.Shutdown();
            }
        };
        game.Loaded+=(_,_)=>{timer.Start();menu.Owner=game;menu.Show();};game.Show();app.Run();
    }
}
