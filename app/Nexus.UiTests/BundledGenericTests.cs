using System.IO;
using Nexus.Core;

internal static partial class Program
{
    private static void CheckBundledGeneric(string output, BundleCatalog catalog)
    {
        string root = Path.Combine(output, "bundled-generic-game"); Directory.CreateDirectory(root);
        string exe = Path.Combine(root, "Game.exe"), proxy = Path.Combine(root, "dxgi.dll");
        File.WriteAllBytes(exe, SyntheticCatalog.Pe("game")); File.WriteAllBytes(proxy, SyntheticCatalog.Pe("ReShade"));
        var target = new GameTarget(root, root, exe, [proxy]); var engine = new InstallerEngine(catalog);
        const string build = "generic-10.8.0", expected = "79871879324053D49931A9F8C1865FCB83E8146DF4A56B146D7A8A14CC7E70FE";
        Check(catalog.VerifyAll() == 18 && LumeniteFxService.ValidateCatalog(catalog).Count == 5 &&
            catalog.GetComponent("versions/renodx-generic-10.8.0/renodx-dlss5.addon64").Sha256 == expected,
            "Actual package verifies 18 embedded sources and identifies five external LumeniteFX files");
        var resources = typeof(Nexus.MainWindow).Assembly.GetManifestResourceNames().Select(n => n.Replace('\\', '/')).ToArray();
        Check(LumeniteFxService.ValidateCatalog(catalog).All(c => !resources.Contains("payload/" + c.PayloadPath, StringComparer.OrdinalIgnoreCase)),
            "No LumeniteFX shader, include or texture is embedded in the application");
        var expectedResources = catalog.Manifest.Components.Where(c => c.Source.Length == 0 && !c.PayloadPath.StartsWith("templates/", StringComparison.Ordinal))
            .Select(c => "payload/" + c.PayloadPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Check(resources.Where(r => r.StartsWith("payload/", StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(expectedResources),
            "The application embeds only catalog-listed bundled payloads");
        foreach (var api in new[] { GraphicsApi.Direct3D11, GraphicsApi.Direct3D12 })
        foreach (var route in new[] { SetupRoute.NativeDlss, SetupRoute.Feeder })
        {
            var plan = engine.BuildPlan(target, WithFixtureLumenite(new(Route: route, NativeDlssConfirmed: true, GraphicsApi: api)));
            Check(plan.CanInstall && plan.AddonBuildId == build && plan.Family == "Generic" &&
                plan.Files.Single(f => f.Component == "renodx-dlss5.addon64").ExpectedHash == expected &&
                (route != SetupRoute.NativeDlss || !plan.Files.Any(f => f.Component == "dlss5-feed.addon64")),
                "Actual Generic v10.8.0 plans " + api + "/" + route + " with the selected route's files");
        }
        string custom = Path.Combine(output, "supplied-generic-custom.addon64");
        using (var source = catalog.OpenSource("payload/versions/renodx-generic-10.8.0/renodx-dlss5.addon64"))
        using (var destination = File.Create(custom)) source.CopyTo(destination);
        var customPlan = engine.BuildPlan(target, WithFixtureLumenite(new(Profile: "experimental", ExperimentalAddon: custom,
            Route: SetupRoute.NativeDlss, NativeDlssConfirmed: true, GraphicsApi: GraphicsApi.Direct3D11)));
        Check(customPlan.CanInstall && customPlan.Family == "Generic" && !customPlan.Files.Any(f => f.Component == "dlss5-feed.addon64"),
            "Actual Generic binary is accepted as Custom for native DX11 without Feeder");
        var install = engine.BuildPlan(target, WithFixtureLumenite(new(Route: SetupRoute.NativeDlss, NativeDlssConfirmed: true, GraphicsApi: GraphicsApi.Direct3D12)));
        engine.Install(install);
        Check(FileSafety.Hash(Path.Combine(root, "renodx-dlss5.addon64")) == expected && !File.Exists(Path.Combine(root, "renodx-dlss.addon64")),
            "Actual Generic bytes install only under their canonical name in the isolated fixture");
        Check(new GameInventory(catalog).Inspect(target).Components.Any(c => c.Name == "RenoDX Generic" && c.Version.Contains("10.8.0")),
            "Inventory identifies the actual installed Generic version by package hash");
        var previous = engine.BuildPlan(target, new(Route: SetupRoute.NativeDlss, NativeDlssConfirmed: true, GraphicsApi: GraphicsApi.Direct3D12,
            AddonBuild: "shortfuse-20261016"));
        Check(!previous.CanInstall && previous.Files.Any(f => f.Component == "renodx-dlss5.addon64" && f.Action == Operation.Blocked),
            "Switching from the actual Generic default to ShortFuse requires backup and replacement approval");
    }
}
