using System.Collections.Generic;

namespace Latte.Modules;

// What the gameplay module is doing this instant, published once per tick for the HUD. A feature that is merely switched on
// in the menu is not "live": aim is live while its key is held (or its mode is Always), rage while armed, flight while flying.
internal sealed record LiveFeatures(bool Rage,bool RageBusy,bool Aim,bool Trigger,bool Flight,bool FreeCamera)
{
    internal static readonly LiveFeatures None=new(false,false,false,false,false,false);
}

internal sealed record ActiveEntry(string Name,string Detail,string Key,bool Busy);

// The HUD's Active list: only features that are doing something right now, each with the key that drives it. Pure, so it can be
// checked without a window.
internal static class ActiveFeatures
{
    internal static IReadOnlyList<ActiveEntry> Entries(ControlSettings s,LiveFeatures live)
    {
        var list=new List<ActiveEntry>();
        string Mode(string mode)=>s.Text(mode) switch{"Toggle"=>" · toggle","Hold"=>" · hold",_=>""};
        string Key(string key,string mode)=>s.Text(mode)=="Always"?"always":s.Text(key);
        // Entries are armed-state, not firing-state: a Hold-mode feature appears here whenever its card toggle is
        // on, even while the user isn't holding the key. Busy lights up when the feature is actually engaging this
        // tick (aimKey held and tracking, trigger pulling, rage striking, flight carrying) so the HUD can tint it.
        if(s.Toggle("rage.enabled"))list.Add(new("Rage",s.Text("rage.method")+(s.Toggle("rage.safe")?" · safety":"")+Mode("rage.key.mode"),Key("rage.key","rage.key.mode"),live.RageBusy));
        if(s.Toggle("aim.enabled"))list.Add(new("Aim Assist",s.Text("aim.method")+Mode("aim.key.mode"),Key("aim.key","aim.key.mode"),live.Aim));
        if(s.Toggle("trigger.enabled"))list.Add(new("Triggerbot",Mode("trigger.key.mode").TrimStart(' ','·'),Key("trigger.key","trigger.key.mode"),live.Trigger));
        if(s.Toggle("esp.enabled"))list.Add(new("ESP","",string.Empty,false));
        if(s.Toggle("move.enabled")&&s.Toggle("move.flight"))list.Add(new("Flight","",Key("move.fly","move.fly.mode"),live.Flight));
        if(live.FreeCamera)list.Add(new("Free Camera","",Key("world.free","world.free.mode"),true));
        if(s.Toggle("move.enabled"))
        {
            if(s.Toggle("move.noclip"))list.Add(new("Noclip",Mode("move.noclip.key.mode").TrimStart(' ','·'),Key("move.noclip.key","move.noclip.key.mode"),false));
            if(s.Toggle("move.teleport"))list.Add(new("Click Teleport","",s.Text("move.tp"),false));
            if(s.Toggle("move.infinitejump"))list.Add(new("Infinite Jump","",s.Text("move.jump"),false));
            if(s.Toggle("move.speed.enabled"))list.Add(new("Speed","x"+s.Number("move.speed")+" "+Mode("move.speed.key.mode").TrimStart(' ','·'),Key("move.speed.key","move.speed.key.mode"),false));
        }
        if(s.Toggle("misc.interact"))list.Add(new("Auto Interact","",string.Empty,false));
        if(s.Toggle("misc.afk"))list.Add(new("Anti AFK","",string.Empty,false));
        return list;
    }
}
