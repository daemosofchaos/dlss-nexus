namespace Nexus.Core;

// Add-on families are the mutually exclusive sets of neural-rendering add-ons Nexus can manage.
// One family owns the active add-on; some families, such as GITC Uplift, ship companion files too.
public static class AddonFamilies
{
    public const string Controller = "Controller";
    public const string Generic = "Generic";
    public const string Uplift = "Uplift";

    // Uplift keeps its own nvngx_dlssnr.dll beside its add-on so it never collides with the game's copy.
    public const string UpliftRuntimeFolder = "GITC-Uplift";

    public static readonly string[] All = [Controller, Generic, Uplift];
    public static readonly string[] ScopeNames = ["addons", "shaders", "game"];

    public static bool IsKnown(string family) => Array.IndexOf(All, family) >= 0;

    // Fallback display names for catalogs that do not label a family themselves.
    public static string DefaultLabel(string family) => family switch
    {
        Controller => "ShortFuse",
        Generic => "RenoDX Generic",
        Uplift => "GITC Uplift",
        _ => family
    };

    public static string AddonFileName(string family) => family switch
    {
        Controller => "renodx-dlss.addon64",
        Generic => "renodx-dlss5.addon64",
        Uplift => "gitc-uplift.addon64",
        _ => throw new InvalidOperationException("The package uses an unknown add-on family.")
    };

    // Files that provide neural rendering and therefore cannot coexist with another family's add-on.
    public static bool IsNeuralAddon(string fileName) =>
        fileName.StartsWith("renodx-dlss", StringComparison.OrdinalIgnoreCase) ||
        fileName.Equals("gitc-uplift.addon64", StringComparison.OrdinalIgnoreCase);

    // Families that supply their own neural inputs inside the game's process. They never use the
    // DirectX 10 Feeder helper, so the route answer only changes the guidance Nexus shows.
    public static bool RunsInGameProcess(string family) => family == Uplift;
}
