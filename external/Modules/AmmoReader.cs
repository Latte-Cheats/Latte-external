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

    // Walks the HUD's EquippedDisplay cards (same path AmmoReader uses) and returns the Name of the one whose
    // Container/Details is visible. In Rivals the game names each Container-child after the weapon it represents
    // (e.g. "Primary", "Secondary", "Melee", or sometimes the weapon class). The EquippedDisplay children are named
    // "EquippedDisplay" uniformly, so we inspect each child's Name regardless of filter: the first child under the
    // equipped-visible path whose Name is NOT "EquippedDisplay" is the weapon slot, and the TextLabels inside hold
    // the name text.
    internal static string ReadEquippedWeapon(ProcessMemory memory,ulong localPlayer,string localName,Action<string>? diag=null)
    {
        try
        {
            ulong node=memory.Find(localPlayer,"PlayerGui");
            foreach(var name in new[]{"MainGui","MainFrame","FighterInterfaces",localName,"BottomRight","Container"})
            {
                if(node==0)return "";
                node=memory.Find(node,name);
            }
            if(node==0)return "";
            int dumpIdx=0;
            foreach(var display in memory.Children(node,60))
            {
                string displayName=memory.Name(display);
                ulong details=memory.Find(memory.Find(display,"Container"),"Details");
                if(details==0)continue;
                bool visible=false;
                try{visible=memory.Read<byte>(details+1837)!=0;}catch{}
                if(!visible)continue;
                // Diagnostic: dump the equipped display's structure the first time we hit this path. One-shot per app
                // run so the log does not flood. Walks up to depth 3, listing class:name of every descendant.
                if(diag!=null && !_dumpedHud)
                {
                    _dumpedHud=true;
                    var sb=new System.Text.StringBuilder();
                    sb.Append("HUD equipped display name=\"").Append(displayName).Append("\" tree: ");
                    DumpHudTree(memory,display,sb,0,3);
                    diag(sb.ToString());
                }
                // Strategy A: the display's own name is sometimes the weapon name.
                if(!string.IsNullOrEmpty(displayName) && !string.Equals(displayName,"EquippedDisplay",StringComparison.Ordinal)) return displayName;
                // Strategy B: scan Details and Container for named text labels. Try common Rivals HUD names.
                foreach(var probe in new[]{"WeaponName","Name","WeaponTitle","Header","HeaderBar","TitleContainer","NameContainer"})
                {
                    string t=Title(memory,memory.Find(details,probe));
                    if(IsWeaponName(t)) return t.Trim();
                    t=Title(memory,memory.Find(memory.Find(display,"Container"),probe));
                    if(IsWeaponName(t)) return t.Trim();
                }
                // Strategy C: walk every descendant up to depth 3, read any Title text, return the first that looks
                // like a weapon name (non-empty, has a letter, not pure digits, not a known numeric caption).
                string found=FindWeaponText(memory,display,0,3);
                if(found.Length>0) return found;
                dumpIdx++;
                if(dumpIdx>4) break;
            }
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
        return "";
    }

    static bool _dumpedHud;

    static bool IsWeaponName(string s)
    {
        if(string.IsNullOrWhiteSpace(s)) return false;
        s=s.Trim();
        if(s.Length<2||s.Length>40) return false;
        bool hasLetter=false;
        foreach(var c in s){if(char.IsLetter(c))hasLetter=true;}
        return hasLetter;
    }

    static string FindWeaponText(ProcessMemory memory,ulong node,int depth,int maxDepth)
    {
        if(depth>=maxDepth||node==0) return "";
        try
        {
            foreach(var child in memory.Children(node,32))
            {
                try
                {
                    string childName=memory.Name(child);
                    // A TextLabel named "Title" is the common Roblox pattern - read its text at +2608.
                    if(childName=="Title")
                    {
                        string t=memory.String(child+2608);
                        if(IsWeaponName(t)) return t.Trim();
                    }
                    // Recurse.
                    string deeper=FindWeaponText(memory,child,depth+1,maxDepth);
                    if(deeper.Length>0) return deeper;
                }
                catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
            }
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
        return "";
    }

    static void DumpHudTree(ProcessMemory memory,ulong node,System.Text.StringBuilder sb,int depth,int maxDepth)
    {
        if(depth>=maxDepth||node==0) return;
        try
        {
            foreach(var child in memory.Children(node,32))
            {
                try
                {
                    string indent=new string(' ',depth*2);
                    sb.Append(indent).Append(memory.Class(child)).Append(":").Append(memory.Name(child));
                    // If it is a TextLabel-ish class, also include the Text content.
                    try { string t=memory.String(child+2608); if(!string.IsNullOrWhiteSpace(t) && t.Length<60) sb.Append(" text=\"").Append(t).Append("\""); } catch {}
                    sb.Append("; ");
                    DumpHudTree(memory,child,sb,depth+1,maxDepth);
                }
                catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
            }
        }
        catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
    }
}
