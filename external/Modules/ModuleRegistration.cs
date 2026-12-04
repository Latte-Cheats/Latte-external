using System.Collections.Generic;

namespace Latte.Modules;

public static class ModuleRegistration
{
    // Explicit, compiled registration. Files are never discovered or executed dynamically.
    public static IEnumerable<IExternalModule> Create()
    {
        // After implementing a module: yield return new YourModule();
        yield break;
    }
}
