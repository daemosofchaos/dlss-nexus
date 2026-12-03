namespace Nexus.Core;

public sealed partial class BundleCatalog
{
    // Families are optional in the catalog: a family with no definition uses the bundled preset,
    // keeps the neural runtime beside the game executable and has no companion files.
    public AddonFamilyDefinition Family(string name) =>
        Manifest.AddonFamilies.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? new() { Name = name };

    public IEnumerable<AddonFamilyDefinition> Families => Manifest.AddonFamilies;

    public string FamilyLabel(string name) => Family(name).Label is { Length: > 0 } label ? label : AddonFamilies.DefaultLabel(name);

    public IEnumerable<AddonCompanion> Companions(string name) => Family(name).Companions;

    public bool IsCompanionPayload(string payloadPath) => Manifest.AddonFamilies
        .SelectMany(f => f.Companions)
        .Any(c => c.PayloadPath.Equals(payloadPath, StringComparison.OrdinalIgnoreCase));

    public bool IsAddonBuildPayload(string payloadPath) =>
        Manifest.AddonBuilds.Any(b => b.PayloadPath.Equals(payloadPath, StringComparison.OrdinalIgnoreCase));

    public bool IsNeuralRuntimePayload(string payloadPath) =>
        Manifest.NeuralRuntimeBuilds.Any(b => b.PayloadPath.Equals(payloadPath, StringComparison.OrdinalIgnoreCase));

    // Components that are installed by an explicit, selection-aware step rather than the
    // generic component sweep.
    public bool IsSelectablePayload(Component component) =>
        IsAddonBuildPayload(component.PayloadPath) || IsNeuralRuntimePayload(component.PayloadPath) ||
        IsCompanionPayload(component.PayloadPath) || component.TargetPath == "nvngx_dlssnr.dll" ||
        AddonFamilies.All.Any(f => AddonFamilies.AddonFileName(f).Equals(component.TargetPath, StringComparison.OrdinalIgnoreCase));

    private void ValidateFamilyCatalog()
    {
        var rows = Manifest.AddonFamilies;
        if (rows.Count > AddonFamilies.All.Length ||
            rows.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != rows.Count)
            throw new InvalidOperationException("The package add-on family catalog is invalid.");
        HashSet<string> destinations = new(StringComparer.OrdinalIgnoreCase);
        foreach (var family in rows)
        {
            if (!AddonFamilies.IsKnown(family.Name) || family.Label.Length > 160 || family.Notes.Length > 1000)
                throw new InvalidOperationException("The package add-on family catalog is invalid.");
            if (family.RuntimeFolder.Length != 0 &&
                (Path.IsPathRooted(family.RuntimeFolder) || family.RuntimeFolder.Contains('\\') || family.RuntimeFolder.Contains(':') ||
                 family.RuntimeFolder.Split('/').Any(p => p is "" or "." or "..")))
                throw new InvalidOperationException("A package add-on family has an invalid runtime folder.");
            foreach (var companion in family.Companions)
            {
                if (!AddonFamilies.ScopeNames.Contains(companion.Scope) || companion.Label.Length > 160 ||
                    AddonFamilies.IsKnown(companion.TargetPath) || string.IsNullOrEmpty(companion.TargetPath))
                    throw new InvalidOperationException("A package add-on companion is configured incorrectly.");
                if (!destinations.Add(companion.Scope + "/" + companion.TargetPath))
                    throw new InvalidOperationException("Two package add-on companions share a destination.");
                var component = GetComponent(companion.PayloadPath);
                if (component.TargetPath != companion.TargetPath)
                    throw new InvalidOperationException("A package add-on companion destination is inconsistent.");
                if ((companion.TargetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                     companion.TargetPath.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)) &&
                    !(component.Source.Length == 0))
                    throw new InvalidOperationException("A package add-on companion binary must be bundled.");
            }
        }
    }
}
