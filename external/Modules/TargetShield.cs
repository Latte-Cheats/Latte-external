using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Latte.Modules;

// Names that mark a target the shot cannot hurt: spawn protection / invincibility, and the Katana's defensive ability.
// Rivals keeps status effects as children of the Humanoid's Status object (seen live, lobby build version-a6be0dc9d0dd480e); the
// exact effect names were NOT observed, so this matches by keyword and every unfamiliar marker is logged for the next pass.
internal static class TargetShield
{
    static readonly Regex Immortal=new("invinc|immortal|invuln|forcefield|force_field|spawnprot|protect|god ?mode|shield|ghost",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Katana=new("katana|parry|deflect|reflect|riposte|counter",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly HashSet<string> BodyClasses=new(StringComparer.Ordinal)
        {"Part","MeshPart","UnionOperation","Accessory","Shirt","Pants","BodyColors","Humanoid","LocalScript","ModuleScript","Script","Tool","Animator","HumanoidDescription","IKControl","Attachment","Motor6D","Weld","WeldConstraint"};
    static readonly HashSet<string> KnownNames=new(StringComparer.Ordinal){"Status","Animator","Health","Animate","Body Colors","Humanoid","HumanoidRootPart"};
    internal static bool BodyClass(string cls)=>BodyClasses.Contains(cls);
    internal static bool KnownName(string name)=>KnownNames.Contains(name)||name.EndsWith("Scale",StringComparison.Ordinal)||name.EndsWith("IKControl",StringComparison.Ordinal);
    // Null when the name says nothing about protection.
    internal static string? Classify(string cls,string name)
    {
        if(cls=="ForceField")return "immortal (ForceField)";
        if(name.Length==0||name.Length>64)return null;
        if(Immortal.IsMatch(name))return "immortal ("+name+")";
        if(Katana.IsMatch(name)&&cls!="Tool")return "katana ability ("+name+")";
        return null;
    }
}
