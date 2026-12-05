using System.Collections.Generic;

namespace Latte.Modules;

public static class ModuleRegistration
{
    // Explicit, compiled registration. Files are never discovered or executed dynamically.
    public static IEnumerable<IExternalModule> Create()
    {
        yield return new GameplayModule();
        yield return new LocalHudModule();
        // After implementing a module: yield return new YourModule();
        yield break;
    }
}
