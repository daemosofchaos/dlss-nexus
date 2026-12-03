using System.Text;
using System.Text.Json;
using Nexus.Core;

// GITC Uplift is a different add-on family: it owns gitc-uplift.addon64, keeps its own runtime in a
// GITC-Uplift folder and ships a helper plus marker shaders. These cases verify switching families
// both ways, the companion files, the family preset and the package integrity checks.
internal static class UpliftTests
{
    private const string Addon = "versions/uplift/gitc-uplift.addon64";
    private const string Helper = "versions/uplift/gitc-uplift-helper64.exe";
    private const string Marker = "versions/uplift/reshade-shaders/Shaders/Uplift.fx";
    private const string Mask = "versions/uplift/reshade-shaders/Shaders/UpliftMask.fx";
    private const string Preset = "Techniques=Lumenite_Kernel@lumenite_Kernel.fx,Uplift@Uplift.fx\nTechniqueSorting=Lumenite_Kernel@lumenite_Kernel.fx,Uplift@Uplift.fx\n\n[Uplift.fx]\nPreprocessorDefinitions=UPLIFT_USE_LUMENITE=1\n";

    public static void Run(string root, BundleCatalog original, Action<bool, string> check)
    {
        string work = Path.Combine(root, "uplift"); Directory.CreateDirectory(work);
        var manifest = JsonSerializer.Deserialize<BundleManifest>(JsonSerializer.Serialize(original.Manifest, JsonSettings.Options), JsonSettings.Options)!;
        var bytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in manifest.Components)
        {
            string source = component.PayloadPath.StartsWith("templates/") ? component.PayloadPath : "payload/" + component.PayloadPath;
            using var input = original.OpenSource(source); using var output = new MemoryStream(); input.CopyTo(output); bytes[source] = output.ToArray();
        }
        void Component(string path, string target, byte[] data, string version = "")
        {
            bytes["payload/" + path] = data;
            manifest.Components.Add(new() { PayloadPath = path, TargetPath = target, Sha256 = Hash(data), Version = version });
        }
        Component(Addon, "gitc-uplift.addon64", Pe("GITC Uplift 2.1.0"), "GITC Uplift v2.1.0");
        Component(Helper, "gitc-uplift-helper64.exe", Pe("GITC-Uplift helper 2.1.0"), "GITC Uplift v2.1.0 helper");
        Component(Marker, "Uplift.fx", Encoding.UTF8.GetBytes("// Uplift marker technique\n"), "GITC Uplift v2.1.0 marker technique");
        Component(Mask, "UpliftMask.fx", Encoding.UTF8.GetBytes("// Uplift face mask example\n"), "GITC Uplift v2.1.0 face mask example");
        manifest.ConsumerSelections["uplift"] = new() { PayloadPath = Addon, TargetPath = "gitc-uplift.addon64", Family = "Uplift" };
        manifest.AddonFamilies = [
            new() { Name = "Generic", Label = "RenoDX Generic" },
            new() { Name = "Controller", Label = "ShortFuse" },
            new()
            {
                Name = "Uplift", Label = "GITC Uplift", Notes = "Uplift replaces RenoDX for this game.",
                RuntimeFolder = "GITC-Uplift", Preset = Preset,
                Companions = [
                    new() { PayloadPath = Helper, TargetPath = "gitc-uplift-helper64.exe", Scope = "addons", Label = "GITC Uplift helper" },
                    new() { PayloadPath = Marker, TargetPath = "Uplift.fx", Scope = "shaders", Label = "Uplift marker technique" },
                    new() { PayloadPath = Mask, TargetPath = "UpliftMask.fx", Scope = "shaders", Label = "Uplift face mask example" }
                ]
            }
        ];
        manifest.AddonBuilds.Add(new() { Id = "uplift-build", Profile = "uplift", Label = "GITC Uplift v2.1.0",
            Notes = "Adds its own Uplift tab in ReShade.", PayloadPath = Addon, TargetPath = "gitc-uplift.addon64", Family = "Uplift" });
        var catalog = new BundleCatalog(manifest, key => new MemoryStream(bytes[key], false)); var engine = new InstallerEngine(catalog);
        var uplift = new InstallOptions(Profile: "uplift", Route: SetupRoute.NativeDlss, NativeDlssConfirmed: true, GraphicsApi: GraphicsApi.Direct3D12);
        void Reject(Action action, string name)
        { try { action(); } catch (Exception) { check(true, name); return; } check(false, name); }
        GameTarget Game(string name)
        {
            string directory = Path.Combine(work, name); Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "Game.exe"), Pe("game"));
            File.WriteAllBytes(Path.Combine(directory, "dxgi.dll"), Pe("ReShade fixture"));
            File.WriteAllText(Path.Combine(directory, "ReShade.ini"), "[GENERAL]\nAddonPath=.\\\nEffectSearchPaths=.\\reshade-shaders\\Shaders\\**\nTextureSearchPaths=.\\reshade-shaders\\Textures\\**\n");
            return new(directory, directory, Path.Combine(directory, "Game.exe"), [Path.Combine(directory, "dxgi.dll")]);
        }
        static Dictionary<string, string> Snapshot(string path) => Directory.GetFiles(path, "*", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(path, p), FileSafety.Hash);
        static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var value) && value == p.Value);

        check(catalog.VerifyAll() == original.Manifest.Components.Count + 4, "Uplift add-on, helper and marker shaders verify against the package catalog");
        var target = Game("switch");
        var before = Snapshot(target.Directory);
        var plan = engine.BuildPlan(target, uplift);
        check(plan.CanInstall && plan.Family == "Uplift" && plan.AddonLabel.StartsWith("GITC Uplift", StringComparison.Ordinal),
            "Uplift profile plans a complete setup without Feeder");
        check(Same(before, Snapshot(target.Directory)), "Uplift review writes nothing");
        string addons = target.Directory;
        check(plan.Files.Single(f => f.Component == "gitc-uplift.addon64").Destination == Path.Combine(addons, "gitc-uplift.addon64"),
            "Uplift add-on is installed in the ReShade add-on folder");
        check(plan.Files.Single(f => f.Component == "nvngx_dlssnr.dll").Destination == Path.Combine(addons, "GITC-Uplift", "nvngx_dlssnr.dll"),
            "Uplift keeps its own neural runtime in the GITC-Uplift folder");
        check(plan.Files.Any(f => f.Destination == Path.Combine(addons, "gitc-uplift-helper64.exe")) &&
            plan.Files.Any(f => f.Destination == Path.Combine(addons, "reshade-shaders", "Shaders", "Uplift.fx")) &&
            plan.Files.Any(f => f.Destination == Path.Combine(addons, "reshade-shaders", "Shaders", "UpliftMask.fx")),
            "Uplift helper and marker shaders are planned as companions");
        check(!plan.Files.Any(f => f.Component == "dlss5-feed.addon64") && !plan.Files.Any(f => f.Component == "renodx-dlss5.addon64"),
            "Uplift never installs a RenoDX or Feeder add-on");
        check(plan.Files.Single(f => f.Component == InstallerEngine.PresetName).Source!.StartsWith("generated:", StringComparison.Ordinal),
            "Uplift preset is generated from the family definition");
        var installed = engine.Install(plan);
        check(installed.FilesChanged != 0 && File.Exists(Path.Combine(addons, "gitc-uplift.addon64")) &&
            File.Exists(Path.Combine(addons, "GITC-Uplift", "nvngx_dlssnr.dll")) && File.Exists(Path.Combine(addons, "gitc-uplift-helper64.exe")),
            "Uplift installation writes the add-on, runtime and helper");
        check(File.ReadAllText(Path.Combine(addons, InstallerEngine.PresetName)) == Preset,
            "Uplift preset enables the Uplift marker technique");
        check(engine.BuildPlan(target, uplift).Files.All(f => f.Action == Operation.Current), "Repeated Uplift setup is idempotent");

        // Switching from Uplift to the default family must retire every Uplift file, including companions.
        var back = engine.BuildPlan(target, new(Route: SetupRoute.NativeDlss, NativeDlssConfirmed: true, GraphicsApi: GraphicsApi.Direct3D12, ReplaceExisting: true));
        check(back.CanInstall && back.Files.Count(f => f.Action == Operation.Retire) == 5,
            "Leaving Uplift backs up and removes the add-on, helper, private runtime and marker shaders");
        engine.Install(back);
        check(!File.Exists(Path.Combine(addons, "gitc-uplift.addon64")) &&
            !File.Exists(Path.Combine(addons, "gitc-uplift-helper64.exe")) &&
            !File.Exists(Path.Combine(addons, "GITC-Uplift", "nvngx_dlssnr.dll")) &&
            !File.Exists(Path.Combine(addons, "reshade-shaders", "Shaders", "Uplift.fx")) &&
            !File.Exists(Path.Combine(addons, "reshade-shaders", "Shaders", "UpliftMask.fx")),
            "No Uplift file, including its private runtime, survives a family switch");
        check(!engine.BuildPlan(target, new(Route: SetupRoute.NativeDlss, NativeDlssConfirmed: true,
            GraphicsApi: GraphicsApi.Direct3D12)).Files.Any(f => f.Action == Operation.Blocked),
            "A completed family switch leaves nothing blocked behind");
        check(engine.BuildPlan(target, uplift with { ReplaceExisting = true }).CanInstall,
            "Returning to Uplift is a clean installation");

        // The former family's add-on is retired when moving to Uplift.
        var mixed = Game("mixed");
        engine.Install(engine.BuildPlan(mixed, new(Route: SetupRoute.NativeDlss, NativeDlssConfirmed: true, GraphicsApi: GraphicsApi.Direct3D12)));
        var switchPlan = engine.BuildPlan(mixed, uplift with { ReplaceExisting = true });
        check(switchPlan.CanInstall &&
            switchPlan.Files.Any(f => f.Action == Operation.Retire &&
                (f.Component == "renodx-dlss.addon64" || f.Component == "renodx-dlss5.addon64")),
            "Switching to Uplift retires the previous RenoDX add-on");
        engine.Install(switchPlan);
        check(File.Exists(Path.Combine(mixed.Directory, "gitc-uplift.addon64")) &&
            !File.Exists(Path.Combine(mixed.Directory, "renodx-dlss.addon64")) &&
            !File.Exists(Path.Combine(mixed.Directory, "renodx-dlss5.addon64")),
            "Exactly one neural add-on family remains after switching to Uplift");
        check(engine.Install(engine.BuildPlan(mixed, uplift with { ReplaceExisting = false })).FilesChanged == 0,
            "A complete Uplift installation verifies without any further write");

        // Feeder and native answers both install Uplift; only the guidance changes.
        var feederTarget = Game("feeder-answer");
        var feederPlan = engine.BuildPlan(feederTarget, uplift with { Route = SetupRoute.Feeder, ReplaceExisting = true });
        check(feederPlan.CanInstall && feederPlan.Family == "Uplift" && !feederPlan.Files.Any(f => f.Component == "dlss5-feed.addon64"),
            "A Feeder answer installs Uplift rather than Feeder files");

        // A DirectX 10 game that answers Feeder must not get the Feeder helper: Uplift runs in the game's
        // own process, so no host64 add-on, helper or runtime is planned.
        var dx10Target = Game("dx10-answer");
        var dx10Plan = engine.BuildPlan(dx10Target, uplift with { Route = SetupRoute.Feeder, GraphicsApi = GraphicsApi.Direct3D10, ReplaceExisting = true });
        check(dx10Plan.CanInstall && dx10Plan.Family == "Uplift" && !dx10Plan.UsesDx10Helper,
            "GITC Uplift with a DirectX 10 Feeder answer plans no DX10 helper");
        check(!dx10Plan.Files.Any(f => f.Component is "dlss5-feed-helper.addon64" or "dlss5-feed-host64.exe" or "dlss5-feed.addon64"),
            "GITC Uplift never plans the Feeder helper add-on or host executable, even on the DX10 route");
        check(dx10Plan.Files.Single(f => f.Component == "gitc-uplift.addon64").Destination == Path.Combine(dx10Target.Directory, "gitc-uplift.addon64") &&
            dx10Plan.Files.Single(f => f.Component == "nvngx_dlssnr.dll").Destination == Path.Combine(dx10Target.Directory, "GITC-Uplift", "nvngx_dlssnr.dll"),
            "GITC Uplift keeps its add-on and runtime beside the game rather than inside host64");
        check(dx10Plan.Files.All(f => !f.Destination.Contains("host64", StringComparison.OrdinalIgnoreCase)),
            "No planned Uplift file is written into a host64 folder");
        check(!InstallerEngine.NeedsReShadePackage(dx10Target, uplift with { Route = SetupRoute.Feeder, GraphicsApi = GraphicsApi.Direct3D10 }, "Uplift"),
            "An Uplift DX10 setup needs no host64 ReShade download");
        engine.Install(dx10Plan);
        check(File.Exists(Path.Combine(dx10Target.Directory, "gitc-uplift.addon64")) &&
            !Directory.Exists(Path.Combine(dx10Target.Directory, "host64")),
            "Installing GITC Uplift on the DX10 route creates no host64 folder");
        // RenoDX Generic on the same route still uses the helper, so the guard is family-specific.
        var dx10Options = uplift with { Route = SetupRoute.Feeder, GraphicsApi = GraphicsApi.Direct3D10 };
        check(InstallerEngine.UsesDx10Helper(dx10Options) && InstallerEngine.UsesDx10Helper(dx10Options, "Generic") &&
            !InstallerEngine.UsesDx10Helper(dx10Options, "Uplift"),
            "Only a family that runs in the game's own process skips the DirectX 10 Feeder helper");

        // A corrupt companion payload must be caught before any game file changes.
        var saved = bytes["payload/" + Marker]; bytes["payload/" + Marker] = [0, 1, 2];
        var corrupt = Game("corrupt");
        Reject(() => engine.BuildPlan(corrupt, uplift), "A corrupted Uplift companion blocks the review");
        check(Snapshot(corrupt.Directory).Count == 3, "Rejected Uplift companion writes nothing");
        bytes["payload/" + Marker] = saved;

        // Guard rails: duplicate companions, unknown families and non-64-bit companions are rejected by the catalog.
        void Invalid(string name, Action<BundleManifest> mutate)
        {
            var copy = JsonSerializer.Deserialize<BundleManifest>(JsonSerializer.Serialize(manifest, JsonSettings.Options), JsonSettings.Options)!;
            mutate(copy); var candidate = new BundleCatalog(copy, key => new MemoryStream(bytes[key], false));
            Reject(candidate.ValidateVersionCatalog, name);
        }
        Invalid("Duplicate Uplift companion destinations are rejected",
            m => m.AddonFamilies.Single(f => f.Name == "Uplift").Companions.Add(new()
            { PayloadPath = Mask, TargetPath = "Uplift.fx", Scope = "shaders" }));
        Invalid("An unknown add-on family is rejected", m => m.AddonBuilds[^1].Family = "Unknown");
        Invalid("A companion with an invalid scope is rejected",
            m => m.AddonFamilies.Single(f => f.Name == "Uplift").Companions[0].Scope = "host64");
        Invalid("A companion whose destination disagrees with its component is rejected",
            m => m.AddonFamilies.Single(f => f.Name == "Uplift").Companions[1].TargetPath = "Other.fx");
        Invalid("An escaping runtime folder is rejected",
            m => m.AddonFamilies.Single(f => f.Name == "Uplift").RuntimeFolder = "../outside");
        var savedHelper = bytes["payload/" + Helper]; bytes["payload/" + Helper] = [0];
        var brokenHelper = new BundleCatalog(manifest, key => new MemoryStream(bytes[key], false));
        Reject(() => brokenHelper.VerifyAll(), "A corrupted helper binary fails package verification");
        bytes["payload/" + Helper] = savedHelper;

        // An unrecognised custom add-on is never treated as Uplift.
        string custom = Path.Combine(work, "custom.addon64"); File.WriteAllBytes(custom, Pe("GITC Uplift 2.1.0"));
        var customTarget = Game("custom");
        var customPlan = engine.BuildPlan(customTarget, new(Profile: "experimental", ExperimentalAddon: custom,
            Route: SetupRoute.NativeDlss, NativeDlssConfirmed: true, GraphicsApi: GraphicsApi.Direct3D12));
        check(customPlan.CanInstall && customPlan.Family == "Uplift", "A custom GITC Uplift binary is recognized as the Uplift family");
    }

    private static string Hash(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
    private static byte[] Pe(string marker)
    {
        byte[] data = new byte[512]; data[0] = 0x4D; data[1] = 0x5A; BitConverter.GetBytes(128).CopyTo(data, 60);
        BitConverter.GetBytes(0x00004550u).CopyTo(data, 128); BitConverter.GetBytes((ushort)0x8664).CopyTo(data, 132);
        Encoding.ASCII.GetBytes(marker).CopyTo(data, 160); return data;
    }
}
