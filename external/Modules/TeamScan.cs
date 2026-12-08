using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Latte.Modules;

// Teammate evidence read from the instance tree, for games that use no Roblox Team. Rivals ships TeammateLabel and AllyLabel
// BillboardGui templates in PlayerScripts/UserInterface (seen live, lobby, build version-a6be0dc9d0dd480e); a teammate gets a clone.
// Where the clone lives in a match was NOT observed, so every place it can plausibly sit is checked and every find is logged:
//   1. a team-named instance anywhere in a remote avatar's character (children, plus Head / HumanoidRootPart / UpperTorso children)
//   2. a team-named instance in the local PlayerGui or Workspace whose ancestors include a remote avatar's character
//   3. the same, resolved through a headshot image string that names the remote player's UserId (Player+184, verified live)
// Nothing is written to the game. Unresolved finds and a periodic structure dump go to data/team-evidence.log.
internal static class TeamEvidence
{
    static readonly Regex TeamName=new("^(team ?mate|ally|allies|friendly)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool IsTeamName(string name)=>name.Length>0&&name.Length<=64&&TeamName.IsMatch(name);
    // A headshot image names a player when a number token in it equals the UserId (rbxthumb://type=AvatarHeadShot&id=123&w=..).
    internal static bool ImageNamesUser(string image,long userId)
    {
        if(userId<=0||image.Length==0||image.Length>512)return false;
        foreach(Match match in Regex.Matches(image,@"\d{3,}"))
            if(long.TryParse(match.Value,out var value)&&value==userId)return true;
        return false;
    }
}

internal sealed class TeamScanner
{
    const ulong UserId=184;
    static readonly HashSet<string> Descend=new(StringComparer.Ordinal){"Head","HumanoidRootPart","UpperTorso","Torso"};
    static readonly HashSet<string> Interesting=new(StringComparer.Ordinal)
        {"BillboardGui","Highlight","SelectionBox","ObjectValue","BoolValue","StringValue","IntValue","Folder","Configuration","Tool","ForceField","BrickColorValue","Color3Value"};
    readonly ProcessMemory memory;
    volatile HashSet<ulong> mates=new();
    volatile bool evidence;
    int running;long lastScan,lastDump;string lastReport="";
    internal TeamScanner(ProcessMemory memory)=>this.memory=memory;
    internal bool IsMate(ulong player)=>mates.Contains(player);
    // True once any team-named instance has been seen this session, resolved to a player or not.
    internal bool Evidence=>evidence;
    // Starts at most one background scan every half second; the result is picked up by the next frame.
    internal void Update(GameFrame frame)
    {
        long now=Environment.TickCount64;
        if(frame.Others.Length==0||now-Interlocked.Read(ref lastScan)<500||Interlocked.CompareExchange(ref running,1,0)!=0)return;
        Interlocked.Exchange(ref lastScan,now);
        Task.Run(()=>
        {
            try{Scan(frame);}
            catch(Exception e)when(e is Win32Exception or InvalidOperationException or ArgumentException or OverflowException){}
            finally{Volatile.Write(ref running,0);}
        });
    }
    string Safe(Func<string> read){try{return read();}catch(Exception e)when(e is Win32Exception or InvalidOperationException){return "";}}
    ulong[] Kids(ulong instance,int limit=400){try{return memory.Children(instance,limit);}catch(Exception e)when(e is Win32Exception or InvalidOperationException){return Array.Empty<ulong>();}}
    void Scan(GameFrame frame)
    {
        var found=new HashSet<ulong>();var notes=new List<string>();bool any=false;
        var owners=frame.Others.ToDictionary(a=>a.Character,a=>a);
        // 1. Marks inside a character.
        foreach(var avatar in frame.Others)
        {
            foreach(var child in Kids(avatar.Character))
            {
                string name=Safe(()=>memory.Name(child));
                if(TeamEvidence.IsTeamName(name)){found.Add(avatar.Player);any=true;notes.Add($"{avatar.Name}: character child '{name}' ({Safe(()=>memory.Class(child))})");}
                else if(Descend.Contains(name))
                    foreach(var inner in Kids(child,200))
                    {
                        string innerName=Safe(()=>memory.Name(inner));
                        if(TeamEvidence.IsTeamName(innerName)){found.Add(avatar.Player);any=true;notes.Add($"{avatar.Name}: {name} child '{innerName}' ({Safe(()=>memory.Class(inner))})");}
                    }
            }
        }
        // 2 and 3. Label clones elsewhere, tied to a player through the parent chain or a headshot image.
        ulong gui=0;try{gui=memory.Find(frame.LocalPlayer,"PlayerGui");}catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
        var roots=new List<(ulong Root,int Depth,string Tag)>{(frame.Workspace,2,"Workspace")};
        if(gui!=0)roots.Add((gui,4,"PlayerGui"));
        foreach(var (root,depth,tag) in roots)
        {
            var queue=new Queue<(ulong,int)>();queue.Enqueue((root,0));int visited=0;
            while(queue.Count>0&&visited++<4000)
            {
                var (instance,level)=queue.Dequeue();
                foreach(var child in Kids(instance,600))
                {
                    string name=Safe(()=>memory.Name(child));
                    if(TeamEvidence.IsTeamName(name))
                    {
                        any=true;var owner=Owner(child,owners,frame);
                        if(owner!=null){found.Add(owner.Player);notes.Add($"{owner.Name}: {tag} label '{name}'");}
                        else notes.Add($"unresolved {tag} label '{name}' ({Safe(()=>memory.Class(child))}) under '{Safe(()=>memory.Name(instance))}'");
                    }
                    if(level<depth)queue.Enqueue((child,level+1));
                }
            }
        }
        if(any)evidence=true;
        mates=found;
        string report=string.Join("; ",notes.OrderBy(n=>n,StringComparer.Ordinal));
        long now=Environment.TickCount64;
        if(report!=lastReport){lastReport=report;Log("team scan: "+(report.Length==0?"nothing team-named found":report));}
        if(!any&&now-Interlocked.Read(ref lastDump)>30000){Interlocked.Exchange(ref lastDump,now);Dump(frame,gui);}
    }
    Avatar? Owner(ulong label,Dictionary<ulong,Avatar> owners,GameFrame frame)
    {
        ulong parent=label;
        for(int i=0;i<12&&parent!=0;i++)
        {
            try{parent=memory.Pointer(parent+GameLayout.Parent);}catch(Exception e)when(e is Win32Exception or InvalidOperationException){return null;}
            if(owners.TryGetValue(parent,out var avatar))return avatar;
        }
        var images=new List<string>();var queue=new Queue<(ulong,int)>();queue.Enqueue((label,0));int visited=0;
        while(queue.Count>0&&visited++<200)
        {
            var (instance,level)=queue.Dequeue();
            foreach(var child in Kids(instance,100))
            {
                string cls=Safe(()=>memory.Class(child));
                if(cls is "ImageLabel" or "ImageButton"){var image=Safe(()=>memory.String(child+1648));if(image.Length>0)images.Add(image);}
                if(level<4)queue.Enqueue((child,level+1));
            }
        }
        foreach(var avatar in frame.Others)
        {
            long id=0;try{id=memory.Read<long>(avatar.Player+UserId);}catch(Exception e)when(e is Win32Exception or InvalidOperationException){}
            if(images.Any(image=>TeamEvidence.ImageNamesUser(image,id)))return avatar;
        }
        return null;
    }
    // Structure dump for the next iteration when nothing team-named exists: unusual instances per avatar, and the top of PlayerGui and Workspace.
    void Dump(GameFrame frame,ulong gui)
    {
        var text=new StringBuilder("team structure dump (no team-named instance found)\n");
        foreach(var avatar in new[]{frame.Local}.Concat(frame.Others))
        {
            text.Append("  avatar ").Append(avatar.Name).Append(" team=").Append(avatar.Team.ToString("X")).Append(" color=").Append(avatar.TeamColor).Append(" neutral=").Append(avatar.Neutral).Append('\n');
            text.Append("    player children: ").Append(Join(Kids(avatar.Player,200))).Append('\n');
            var extras=new List<string>();
            foreach(var child in Kids(avatar.Character))
            {
                string cls=Safe(()=>memory.Class(child)),name=Safe(()=>memory.Name(child));
                if(Interesting.Contains(cls))extras.Add(cls+":"+name);
                if(Descend.Contains(name))
                    foreach(var inner in Kids(child,200))
                    {
                        string innerClass=Safe(()=>memory.Class(inner)),innerName=Safe(()=>memory.Name(inner));
                        if(Interesting.Contains(innerClass)&&innerName!="OriginalSize"&&innerName!="AvatarPartScaleType")extras.Add(name+"/"+innerClass+":"+innerName);
                    }
            }
            text.Append("    character extras: ").Append(string.Join(", ",extras)).Append('\n');
        }
        if(gui!=0)text.Append("  PlayerGui: ").Append(Join(Kids(gui,300))).Append('\n');
        text.Append("  Workspace: ").Append(Join(Kids(frame.Workspace,600)));
        Log(text.ToString());
    }
    string Join(ulong[] children)=>string.Join(", ",children.Select(c=>Safe(()=>memory.Class(c))+":"+Safe(()=>memory.Name(c))).Take(80));
    static void Log(string text)
    {
        try
        {
            var path=Path.Combine(AppContext.BaseDirectory,"data","team-evidence.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if(File.Exists(path)&&new FileInfo(path).Length>120_000)File.WriteAllText(path,"");
            File.AppendAllText(path,FormattableString.Invariant($"[{DateTime.Now:HH:mm:ss}] {text}\n"));
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
}
