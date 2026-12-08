using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
internal static class Program{
 [STAThread]static void Main(){var app=new Application();var notice=new Latte.LaunchNotice("Roblox is not open","Latte is waiting in your system tray. Open Roblox Player to continue.");notice.Loaded+=async(_,_)=>{await Task.Delay(250);var bmp=new RenderTargetBitmap((int)notice.Width,(int)notice.Height,96,96,PixelFormats.Pbgra32);bmp.Render(notice);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var file=File.Create(@"C:\Users\Jayden Pan\Latte - Codex\launch-notice-preview.png"))encoder.Save(file);notice.Close();};app.Run(notice);}
}
