using System;
using System.ComponentModel;
using System.Globalization;

namespace Latte.Modules;

// Magazine and reserve ammunition of the equipped weapon, read from the game's own HUD (read-only). Layout seen live, lobby,
// build version-a6be0dc9d0dd480e: PlayerGui/MainGui/MainFrame/FighterInterfaces/<local name>/BottomRight/Container has one
// EquippedDisplay per weapon; the equipped one has Container/Details visible, and Details/AmmoContainer/Ammo/Title and
// Reserve/Title hold the numbers as text ("13" and " 91"). A weapon without ammo (fists) has empty text, which reads as null.
internal static class AmmoReader
{
    internal readonly record struct Ammo(int Magazine,int Reserve);
    internal static Ammo? Parse(string? magazine,string? reserve)
    {
        if(!int.TryParse(magazine?.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out var mag)||mag<0||mag>9999)return null;
        if(!int.TryParse(reserve?.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out var spare)||spare<0||spare>99999)spare=-1;
        return new(mag,spare);
    }
    internal static Ammo? Read(ProcessMemory memory,GameFrame frame)
    {
        try
        {
            ulong node=memory.Find(frame.LocalPlayer,"PlayerGui");
            foreach(var name in new[]{"MainGui","MainFrame","FighterInterfaces",frame.Local.Name,"BottomRight","Container"})
            {
                if(node==0)return null;
                node=memory.Find(node,name);
            }
            if(node==0)return null;
            foreach(var display in memory.Children(node,60))
            {
                if(memory.Name(display)!="EquippedDisplay")continue;
                ulong details=memory.Find(memory.Find(display,"Container"),"Details");
                if(details==0||memory.Read<byte>(details+1837)==0)continue;
                ulong box=memory.Find(details,"AmmoContainer");
                if(box==0)continue;
                string mag=Title(memory,memory.Find(box,"Ammo")),reserve=Title(memory,memory.Find(box,"Reserve"));
                var parsed=Parse(mag,reserve);
                if(parsed!=null)return parsed;
            }
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
        return null;
    }
    static string Title(ProcessMemory memory,ulong holder)
    {
        if(holder==0)return "";
        ulong label=memory.Find(holder,"Title");
        return label==0?"":memory.String(label+2608);
    }
}
