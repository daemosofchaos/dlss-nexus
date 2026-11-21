using System.Text;
using System.Text.Json;
using Nexus.Core;

internal static class GenericDefaultTests
{
    public static void Run(string root, BundleCatalog original, Action<bool, string> check)
    {
        string work = Path.Combine(root, "generic-default"); Directory.CreateDirectory(work);
        var manifest = JsonSerializer.Deserialize<BundleManifest>(JsonSerializer.Serialize(original.Manifest, JsonSettings.Options), JsonSettings.Options)!;
        var bytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in manifest.Components)
        {
            string key = component.PayloadPath.StartsWith("templates/") ? component.PayloadPath : "payload/" + component.PayloadPath;
            using var source = original.OpenSource(key); using var copy = new MemoryStream(); source.CopyTo(copy); bytes[key] = copy.ToArray();
        }
        foreach (var selection in manifest.ConsumerSelections.Values)
            manifest.Components.Single(c => c.PayloadPath == selection.PayloadPath).TargetPath = selection.TargetPath;
        const string generic = "versions/generic-new.addon64";
        byte[] newBytes = Pe("NRGlobalTone\0NVSDK_NGX_D3D11_CreateFeature\0NVSDK_NGX_D3D11_EvaluateFeature\0NVSDK_NGX_D3D12_CreateFeature\0NVSDK_NGX_D3D12_EvaluateFeature\0");
        bytes["payload/" + generic] = newBytes;
        using (var stream = new MemoryStream(newBytes))
            manifest.Components.Add(new() { PayloadPath = generic, TargetPath = "renodx-dlss5.addon64", Sha256 = FileSafety.Hash(stream), Version = "10.8.0" });
        manifest.ConsumerSelections["default"] = new() { PayloadPath = generic, TargetPath = "renodx-dlss5.addon64", Family = "Generic" };
        manifest.ConsumerSelections["dx10"] = new() { PayloadPath = generic, TargetPath = "renodx-dlss5.addon64", Family = "Generic" };
        manifest.AddonBuilds = [
            new() { Id = "generic-current", Profile = "default", Label = "Generic 10.8", PayloadPath = generic, TargetPath = "renodx-dlss5.addon64", Family = "Generic" },
            new() { Id = "shortfuse", Profile = "default", Label = "ShortFuse", PayloadPath = "renodx-dlss.addon64", TargetPath = "renodx-dlss.addon64", Family = "Controller" },
            new() { Id = "generic-current-dx10", Profile = "dx10", Label = "Generic 10.8 DX10", PayloadPath = generic, TargetPath = "renodx-dlss5.addon64", Family = "Generic" },
            new() { Id = "generic-previous-dx10", Profile = "dx10", Label = "Generic 7 DX10", PayloadPath = "dx10/renodx-dlss5.addon64", TargetPath = "renodx-dlss5.addon64", Family = "Generic" },
            new() { Id = "legacy", Profile = "legacy", Label = "Legacy", PayloadPath = "legacy/renodx-dlss5.addon64", TargetPath = "renodx-dlss5.addon64", Family = "Generic" }
        ];
        var catalog = new BundleCatalog(manifest, key => new MemoryStream(bytes[key], false));
        var engine = new InstallerEngine(catalog);
        GameTarget Game(string name)
        {
            string dir = Path.Combine(work, name); Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "Game.exe"), Pe("game")); File.WriteAllBytes(Path.Combine(dir, "dxgi.dll"), Pe("ReShade"));
            return new(dir, dir, Path.Combine(dir, "Game.exe"), [Path.Combine(dir, "dxgi.dll")]);
        }
        void Reject(Action action, string label)
        { try { action(); } catch (Exception) { check(true, label); return; } check(false, label); }
        var native = new InstallOptions(Route: SetupRoute.NativeDlss, NativeDlssConfirmed: true, GraphicsApi: GraphicsApi.Direct3D12);
        check(catalog.VerifyAll() == original.Manifest.Components.Count + 1, "New Generic default and retained alternatives pass package integrity checks");
        foreach (var api in new[] { GraphicsApi.Direct3D11, GraphicsApi.Direct3D12 })
        foreach (var route in new[] { SetupRoute.NativeDlss, SetupRoute.Feeder })
        {
            var target = Game(api + "-" + route); var options = native with { GraphicsApi = api, Route = route };
            var plan = engine.BuildPlan(target, options);
            check(plan.CanInstall && plan.Family == "Generic" && plan.AddonBuildId == "generic-current" &&
                plan.Files.Any(f => f.Component == "renodx-dlss5.addon64") && !plan.Files.Any(f => f.Component == "renodx-dlss.addon64"),
                api + "/" + route + ": default Generic uses its canonical name");
            check(route == SetupRoute.Feeder || !plan.Files.Any(f => f.Component is "dlss5-feed.addon64" or "dlss5-feed.cfg"),
                api + "/" + route + ": native route never installs Feeder");
            engine.Install(plan);
            check(FileSafety.Hash(Path.Combine(target.Directory, "renodx-dlss5.addon64")) == FileSafety.Hash(new MemoryStream(newBytes)),
                api + "/" + route + ": installation selects the exact Generic bytes");
        }
        var switchTarget = Game("switch");
        engine.Install(engine.BuildPlan(switchTarget, native with { AddonBuild = "shortfuse" }));
        var blocked = engine.BuildPlan(switchTarget, native);
        check(!blocked.CanInstall && blocked.Files.Any(f => f.Component == "renodx-dlss.addon64" && f.Action == Operation.Blocked),
            "Switching from ShortFuse requires replacement approval");
        var switching = engine.BuildPlan(switchTarget, native with { ReplaceExisting = true });
        var switched = engine.Install(switching);
        var receipt = JsonSerializer.Deserialize<InstallReceipt>(File.ReadAllText(Path.Combine(switched.BackupDirectory!, "installation.json")), JsonSettings.Options)!;
        check(!File.Exists(Path.Combine(switchTarget.Directory, "renodx-dlss.addon64")) &&
            File.Exists(Path.Combine(switchTarget.Directory, "renodx-dlss5.addon64")) && receipt.Files.Any(f =>
                f.BackupFile != null && f.Destination.EndsWith("renodx-dlss.addon64") &&
                FileSafety.Hash(Path.Combine(switched.BackupDirectory!, f.BackupFile)) == f.OriginalHash),
            "Approved family switch backs up and retires ShortFuse without duplicate consumers");
        var dx = Game("dx10"); Directory.CreateDirectory(Path.Combine(dx.Directory, "host64"));
        File.WriteAllBytes(Path.Combine(dx.Directory, "host64", "dxgi.dll"), Pe("ReShade host"));
        var dxPlan = engine.BuildPlan(dx, new(GraphicsApi: GraphicsApi.Direct3D10));
        check(dxPlan.CanInstall && dxPlan.AddonBuildId == "generic-current-dx10" && dxPlan.Files.Any(f =>
            f.Destination == Path.Combine(dx.Directory, "host64", "renodx-dlss5.addon64")), "DX10 helper defaults to the new Generic build in host64");
        var oldDx = engine.BuildPlan(dx, new(GraphicsApi: GraphicsApi.Direct3D10, AddonBuild: "generic-previous-dx10"));
        check(oldDx.CanInstall && oldDx.AddonBuildId == "generic-previous-dx10", "The previous DX10 Generic remains selectable");
        string customGeneric = Path.Combine(work, "custom-generic.addon64"), customController = Path.Combine(work, "custom-controller.addon64");
        File.WriteAllBytes(customGeneric, newBytes); File.WriteAllBytes(customController, Pe("RenoDX DLSS controller"));
        foreach (var api in new[] { GraphicsApi.Direct3D11, GraphicsApi.Direct3D12 })
        foreach (string custom in new[] { customGeneric, customController })
        {
            var target = Game("custom-" + api + "-" + Path.GetFileName(custom));
            var plan = engine.BuildPlan(target, native with { GraphicsApi = api, Profile = "experimental", ExperimentalAddon = custom });
            check(plan.CanInstall && !plan.Files.Any(f => f.Component == "dlss5-feed.addon64") && plan.AddonLabel.Contains("Custom"),
                api + ": compatible custom " + Path.GetFileName(custom) + " is usable with native DLSS without Feeder");
            var afterReview = FileSafety.Hash(custom); File.WriteAllBytes(custom, Pe("changed"));
            Reject(() => engine.Install(plan), api + ": changing custom add-on after Review invalidates the plan");
            File.WriteAllBytes(custom, custom == customGeneric ? newBytes : Pe("RenoDX DLSS controller"));
            check(FileSafety.Hash(custom) == afterReview, api + ": custom fixture restored for subsequent cases");
        }
        string incompatible = Path.Combine(work, "generic-dx12-only.addon64");
        File.WriteAllBytes(incompatible, Pe("NRGlobalTone\0NVSDK_NGX_D3D12_CreateFeature\0NVSDK_NGX_D3D12_EvaluateFeature\0"));
        var unknownHooks = engine.BuildPlan(Game("custom-missing-dx11"), native with { Profile = "experimental", ExperimentalAddon = incompatible, GraphicsApi = GraphicsApi.Direct3D11 });
        check(unknownHooks.CanInstall && unknownHooks.Warnings.Any(w => w.Contains("hooks were not identified")) &&
            !unknownHooks.Files.Any(f => f.Component == "dlss5-feed.addon64"),
            "Custom Generic without recognizable DX11 markers remains usable without Feeder and warns about compatibility");
        var unsupportedLegacy = engine.BuildPlan(Game("bundled-missing-dx11"), native with { Profile = "legacy", GraphicsApi = GraphicsApi.Direct3D11 });
        check(!unsupportedLegacy.CanInstall && unsupportedLegacy.Errors.Any(e => e.Contains("hooks were not identified")),
            "Bundled Generic without native DX11 markers remains blocked for native DX11");
        check(engine.BuildPlan(Game("custom-dx12"), native with { Profile = "experimental", ExperimentalAddon = incompatible }).CanInstall,
            "Generic with DX12 hooks remains usable for native DX12 without Feeder");
        Reject(() => engine.BuildPlan(dx, new(GraphicsApi: GraphicsApi.Direct3D10, Profile: "experimental", ExperimentalAddon: customController)),
            "DX10 helper still rejects a Controller custom build");
    }
    private static byte[] Pe(string marker)
    {
        byte[] data = new byte[512]; data[0] = 0x4d; data[1] = 0x5a;
        BitConverter.GetBytes(128).CopyTo(data, 60); BitConverter.GetBytes(0x00004550u).CopyTo(data, 128);
        BitConverter.GetBytes((ushort)0x8664).CopyTo(data, 132); Encoding.ASCII.GetBytes(marker).CopyTo(data, 160); return data;
    }
}
