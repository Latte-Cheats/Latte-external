using System.Collections.Generic;

namespace Latte.Modules;

public static class ModuleRegistration
{
    // Explicit, compiled registration. Files are never discovered or executed dynamically.
    public static IEnumerable<IExternalModule> Create()
    {
        yield return new GameplayModule();
        yield return new LocalHudModule();
        yield return new FishModule();
        yield break;
    }
}
