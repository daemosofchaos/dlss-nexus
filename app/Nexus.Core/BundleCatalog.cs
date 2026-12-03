using System.Reflection;
using System.Text.Json;

namespace Nexus.Core;

public sealed partial class BundleCatalog
{
    private readonly Func<string, Stream> open;
    public BundleManifest Manifest { get; }
    public BundleCatalog(BundleManifest manifest, Func<string, Stream> openSource) { Manifest = manifest; open = openSource; }
    public static BundleCatalog FromEmbedded(Assembly assembly)
    {
        var names = assembly.GetManifestResourceNames().ToDictionary(n => n.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
        Stream Open(string path) => names.TryGetValue(path, out var name)
            ? assembly.GetManifestResourceStream(name)! : throw new InvalidOperationException($"The package is missing {path}.");
        using var json = Open("catalog.json");
        var manifest = JsonSerializer.Deserialize<BundleManifest>(json, JsonSettings.Options)
            ?? throw new InvalidOperationException("The package catalog is invalid.");
        var allowed = manifest.Components.Where(c => c.Source.Length == 0 && !c.PayloadPath.StartsWith("templates/", StringComparison.Ordinal))
            .Select(c => "payload/" + c.PayloadPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (names.Keys.Any(n => n.StartsWith("payload/", StringComparison.OrdinalIgnoreCase) && !allowed.Contains(n)))
            throw new InvalidOperationException("The package contains an unlisted bundled component.");
        return new(manifest, Open);
    }
    public Stream OpenSource(string source) => open(source);
    public Component GetComponent(string payloadPath)
    {
        var entries = Manifest.Components.Where(c => c.PayloadPath.Equals(payloadPath, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (entries.Length != 1) throw new InvalidOperationException($"Invalid package entry: {payloadPath}.");
        return entries[0];
    }
    public void Verify(string source, string expectedHash)
    {
        using var stream = OpenSource(source);
        if (!FileSafety.Hash(stream).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Package integrity check failed: {source}. Obtain a fresh copy of the installer.");
    }
    public string VerifyPreset()
    {
        var component = GetComponent("templates/DLSS-Nexus.ini");
        Verify(component.PayloadPath, component.Sha256);
        return component.Sha256;
    }
    public int VerifyAll()
    {
        ValidateVersionCatalog();
        LumeniteFxService.ValidateCatalog(this);
        foreach (var c in Manifest.Components)
        {
            if (c.Source == LumeniteFxService.SourceName) continue;
            if (c.Source.Length != 0) throw new InvalidOperationException("Unknown package source: " + c.Source);
            Verify(c.PayloadPath.StartsWith("templates/") ? c.PayloadPath : "payload/" + c.PayloadPath, c.Sha256);
        }
        foreach (var build in Manifest.AddonBuilds)
        {
            using var stream = OpenSource("payload/" + build.PayloadPath);
            if (FileSafety.AddonFamily(stream) != build.Family)
                throw new InvalidOperationException($"The package add-on family is incorrect: {build.Id}.");
        }
        foreach (var companion in Manifest.AddonFamilies.SelectMany(f => f.Companions)
                     .Where(c => c.Scope == "addons" && c.TargetPath.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = OpenSource("payload/" + companion.PayloadPath);
            if (!FileSafety.IsX64(stream))
                throw new InvalidOperationException($"The package add-on companion is not 64-bit: {companion.PayloadPath}.");
        }
        foreach (var companion in Manifest.AddonFamilies.SelectMany(f => f.Companions)
                     .Where(c => c.TargetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = OpenSource("payload/" + companion.PayloadPath);
            if (!FileSafety.IsX64(stream))
                throw new InvalidOperationException($"The package add-on companion executable is not 64-bit: {companion.PayloadPath}.");
        }
        foreach (var build in Manifest.NeuralRuntimeBuilds)
        {
            using var stream = OpenSource("payload/" + build.PayloadPath);
            if (!FileSafety.IsX64(stream))
                throw new InvalidOperationException($"The package neural runtime is not 64-bit: {build.Id}.");
        }
        return Manifest.Components.Count(c => c.Source.Length == 0);
    }
}