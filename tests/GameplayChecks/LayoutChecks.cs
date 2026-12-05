using Latte.Modules;
using System.Text.Json;
using System.IO;
using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

internal static class LayoutChecks
{
    internal static void ClientFile(string path)
    {
        string? version=FileVersionInfo.GetVersionInfo(path).FileVersion?.Replace(",",".").Replace(" ","");
        using var stream=File.OpenRead(path);using var image=new PEReader(stream);
        int size=image.PEHeaders.PEHeader?.SizeOfImage??0;
        if(!path.Contains(GameLayout.Build,StringComparison.OrdinalIgnoreCase)||version!=GameLayout.ClientVersion||size!=GameLayout.ImageSize||image.PEHeaders.CoffHeader.Machine!=Machine.Amd64)
            throw new Exception("Client file does not match pinned build metadata");
        stream.Position=0;var hash=Convert.ToHexString(SHA256.HashData(stream));
        Console.WriteLine($"PASS: standalone file metadata: client={version}, imageSize={size}, architecture=x64, SHA256={hash}");
    }
    internal static void Run()
    {
        using var document=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"reference","layout.json")));
        var root=document.RootElement;
        if(root.GetProperty("Roblox Version").GetString()!=GameLayout.Build)throw new Exception("Layout build does not match adapter build");
        if(root.GetProperty("Client Version").GetString()!=GameLayout.ClientVersion)throw new Exception("Layout client version does not match adapter version");
        var offsets=root.GetProperty("Offsets");
        var fields=new (string Group,string Field,ulong Value)[]{
            ("Primitive","Rotation",GameLayout.PrimitiveRotation),("Primitive","Size",GameLayout.PrimitiveSize),("Primitive","Position",GameLayout.Position),("Primitive","Flags",GameLayout.Flags),
            ("BasePart","Transparency",GameLayout.Transparency),("BasePart","Primitive",GameLayout.Primitive),("BasePart","Shape",GameLayout.PartShape),
            ("Camera","CameraType",GameLayout.CameraType),("Camera","FieldOfView",GameLayout.CameraFov),("Camera","Position",GameLayout.CameraPosition),("Camera","Rotation",GameLayout.CameraRotation),
            ("Model","PrimaryPart",GameLayout.ModelPrimaryPart),("Attachment","Position",GameLayout.AttachmentPosition),
            ("ProximityPrompt","HoldDuration",GameLayout.PromptHold),("ProximityPrompt","KeyCode",GameLayout.PromptKey),("ProximityPrompt","MaxActivationDistance",GameLayout.PromptRange),
            ("ProximityPrompt","Enabled",GameLayout.PromptEnabled),("ProximityPrompt","RequiresLineOfSight",GameLayout.PromptLineOfSight),
            ("Lighting","Brightness",GameLayout.Brightness),("Lighting","Ambient",GameLayout.Ambient),("Lighting","FogEnd",GameLayout.FogEnd),("Lighting","GlobalShadows",GameLayout.GlobalShadows),
            ("Workspace","ReadOnlyGravity",GameLayout.WorkspaceGravity),
            ("Humanoid","WalkspeedCheck",GameLayout.WalkSpeedMirror),
            ("Humanoid","EvaluateStateMachine",GameLayout.EvaluateStateMachine),("Humanoid","PlatformStand",GameLayout.PlatformStand),
            ("Lighting","ClockTime",GameLayout.ClockTime),("Humanoid","Jump",GameLayout.Jump)};
        foreach(var field in fields)
            if(offsets.GetProperty(field.Group).GetProperty(field.Field).GetUInt64()!=field.Value)throw new Exception("Layout differs for "+field.Group+"."+field.Field);
        Console.WriteLine($"PASS: {fields.Length} compiled fields agree with the supplied pinned layout (not a runtime validation)");
    }
}
