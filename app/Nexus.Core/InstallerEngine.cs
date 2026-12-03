using System.Text.Json;

namespace Nexus.Core;

public sealed partial class InstallerEngine(BundleCatalog catalog)
{
    public const string PresetName = "DLSS-Nexus.ini";
    public static readonly string[] GraphicsProxyNames = ["dxgi.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "d3d9.dll", "opengl32.dll", "vulkan-1.dll"];
    private static readonly HashSet<string> ConflictingAddons = new(StringComparer.OrdinalIgnoreCase)
        { "deep-fried-chicken.addon64", "alexs-toolkit.addon64" };

    public bool NeedsLumeniteFxPackage(GameTarget target, InstallOptions options)
    {
        var entries = LumeniteFxService.ValidateCatalog(catalog);
        if (entries.Count == 0) return false;
        var configuration = ReShadeSetup.Prepare(target, options.Route);
        var paths = ReShadePaths.Resolve(target, [], configurationText: configuration.Text);
        foreach (var component in entries)
        {
            string destination = ShaderDestination(paths, component.TargetPath);
            if (!string.Equals(FileSafety.ExistingHash(destination), component.Sha256, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string ShaderDestination(ReShadeLocations paths, string relative)
    {
        if (relative.StartsWith("reshade-shaders/Shaders/", StringComparison.Ordinal))
            return FileSafety.SafePath(paths.Shaders, relative[24..]);
        if (relative.StartsWith("reshade-shaders/Textures/", StringComparison.Ordinal))
            return FileSafety.SafePath(paths.Textures, relative[25..]);
        throw new InvalidOperationException("Invalid shader destination.");
    }

    public InstallPlan BuildPlan(GameTarget target, InstallOptions options, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        FileSafety.EnsureNoLinks(target.Directory);
        FileSafety.EnsureGameClosed(target.Executable);
        if (!FileSafety.IsInside(target.Root, target.Directory) || !FileSafety.IsX64(target.Executable) ||
            !Path.GetDirectoryName(target.Executable)!.Equals(target.Directory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected game executable is no longer valid. Search again.");
        // The Feeder helper only carries a RenoDX Generic add-on. A family that runs in the game's own
        // process, such as GITC Uplift, answers the same whichever route is chosen, so no host64 helper
        // is built for it even when the DirectX 10 Feeder route is selected.
        bool helperRequested = UsesDx10Helper(options);
        bool installReShade = target.Proxies.Length == 0;
        if (!installReShade && target.Proxies.Any(p => !FileSafety.IsInside(target.Directory, p) ||
                !Path.GetDirectoryName(p)!.Equals(target.Directory, StringComparison.OrdinalIgnoreCase) || !FileSafety.IsReShade(p)))
            throw new InvalidOperationException("ReShade could not be verified. Install the 64-bit add-on build and search again.");
        if (installReShade)
        {
            if (options.ReShade == null) throw new InvalidOperationException("ReShade is missing. Prepare the official add-on download before previewing.");
            if (options.GraphicsApi is not (GraphicsApi.Direct3D10 or GraphicsApi.Direct3D11 or GraphicsApi.Direct3D12))
                throw new InvalidOperationException("Choose DirectX 10, 11 or 12 for this game before installing ReShade. Vulkan, OpenGL and DirectX 9 are not supported.");
            foreach (string name in GraphicsProxyNames)
            {
                string proxy = Path.Combine(target.Directory, name); FileSafety.EnsureNoLinks(proxy);
                if (File.Exists(proxy) || Directory.Exists(proxy))
                    throw new InvalidOperationException($"{name} already exists. Automatic ReShade setup will not overwrite or chain an existing graphics DLL. Use the official ReShade setup to resolve it, then search again.");
            }
            ReShadeService.ValidatePackage(options.ReShade);
        }
        // Profiles are catalog keys: any reviewed selection the package ships can be installed without
        // a new installer branch. A custom add-on is only accepted for the experimental profile.
        if (string.IsNullOrWhiteSpace(options.Profile) || options.Profile.Length > 64)
            throw new InvalidOperationException("Choose a supported installation profile.");
        string profile = helperRequested && options.Profile == "default" ? "dx10" : options.Profile;
        if (options.Profile != "experimental" && options.ExperimentalAddon != null)
            throw new InvalidOperationException("A custom add-on requires the custom profile.");
        if (!catalog.Manifest.ConsumerSelections.TryGetValue(profile, out var selection))
            throw new InvalidOperationException("Choose a supported installation profile.");
        var addonBuild = catalog.ResolveAddonBuild(profile, options.AddonBuild);
        selection = addonBuild ?? selection;
        var runtimeBuild = catalog.ResolveNeuralRuntimeBuild(options.NeuralRuntimeBuild);
        var runtimeComponent = catalog.GetComponent(runtimeBuild?.PayloadPath ?? "nvngx_dlssnr.dll");
        string family = selection.Family;
        string consumerTarget = selection.TargetPath;
        string consumerSource = "payload/" + selection.PayloadPath;
        string consumerHash = catalog.GetComponent(selection.PayloadPath).Sha256;
        string addonLabel = addonBuild?.Label ?? catalog.FamilyLabel(family) +
            " " + catalog.GetComponent(selection.PayloadPath).Version;
        if (options.Profile == "experimental" && options.ExperimentalAddon is { } custom)
        {
            if (options.AddonBuild != null)
                throw new InvalidOperationException("Choose either a custom add-on or a bundled add-on version, not both.");
            FileSafety.EnsureNoLinks(custom);
            family = FileSafety.AddonFamily(custom);
            consumerTarget = AddonFamilies.AddonFileName(family);
            consumerSource = "custom:" + Path.GetFullPath(custom);
            consumerHash = FileSafety.Hash(custom);
            addonLabel = "Custom add-on: " + Path.GetFileName(custom);
        }
        if (!AddonFamilies.IsKnown(family) || consumerTarget != AddonFamilies.AddonFileName(family))
            throw new InvalidOperationException("The package add-on configuration is invalid.");
        bool uplift = family == AddonFamilies.Uplift;
        // Only a RenoDX Generic add-on can run inside the Feeder helper. Uplift supplies its own neural
        // inputs in the game's own process, so a DirectX 10 Feeder answer installs Uplift rather than a
        // helper. Any other family on that route is a genuine error.
        bool helper = helperRequested && !uplift;
        if (helperRequested && !uplift && family != AddonFamilies.Generic)
            throw new InvalidOperationException("DirectX 10 Feeder requires RenoDX Generic, not ShortFuse. Use Standard, Legacy or a compatible Generic custom build, or choose an add-on family that runs in the game's own process.");
        bool installHostReShade = helper && HostNeedsReShade(target);
        if (installHostReShade)
        {
            if (options.ReShade == null) throw new InvalidOperationException("The DX10 helper needs a 64-bit ReShade download for host64. Prepare it before reviewing.");
            ReShadeService.ValidatePackage(options.ReShade);
        }
        bool genericNativeHooks = false;
        using (var addon = Open(consumerSource))
        {
            if (FileSafety.AddonFamily(addon) != family)
                throw new InvalidOperationException("The selected add-on does not match the package configuration.");
            if (family == "Generic" && options.Route == SetupRoute.NativeDlss &&
                options.GraphicsApi is GraphicsApi.Direct3D11 or GraphicsApi.Direct3D12)
            {
                string api = options.GraphicsApi == GraphicsApi.Direct3D11 ? "D3D11" : "D3D12";
                genericNativeHooks = FileSafety.ContainsMarker(addon, "NVSDK_NGX_" + api + "_CreateFeature") &&
                    FileSafety.ContainsMarker(addon, "NVSDK_NGX_" + api + "_EvaluateFeature");
            }
        }
        using (var runtime = Open("payload/" + runtimeComponent.PayloadPath))
            if (!FileSafety.IsX64(runtime)) throw new InvalidOperationException("The selected neural runtime is not 64-bit.");
        var plan = new InstallPlan
        {
            Target = target, Options = options, Family = family,
            AddonBuildId = consumerSource.StartsWith("custom:", StringComparison.Ordinal) ? null : addonBuild?.Id,
            NeuralRuntimeBuildId = runtimeBuild?.Id, AddonLabel = addonLabel.Trim(),
            NeuralRuntimeLabel = runtimeBuild?.Label ?? "DLSS-NR " + runtimeComponent.Version
        };
        if (addonBuild?.Notes is { Length: > 0 } addonNotes && !consumerSource.StartsWith("custom:", StringComparison.Ordinal)) plan.Warnings.Add(addonNotes);
        if (runtimeBuild?.Notes is { Length: > 0 } runtimeNotes) plan.Warnings.Add(runtimeNotes);
        string familyNotes = catalog.Family(family).Notes;
        if (familyNotes.Length != 0) plan.Warnings.Add(familyNotes);
        // Uplift supplies the neural inputs itself, so a Feeder answer installs Uplift rather than Feeder files.
        bool feeder = options.Route == SetupRoute.Feeder && !uplift;
        if (options.GraphicsApi == GraphicsApi.Unsupported && !uplift)
            plan.Errors.Add("This graphics API is not supported. Use DirectX 10, 11 or 12 if the game offers it.");
        var reShadeConfiguration = ReShadeSetup.Prepare(target, options.Route);
        var paths = ReShadePaths.Resolve(target, plan.Warnings, configurationText: reShadeConfiguration.Text);
        LumeniteFxService.ValidateCatalog(catalog);
        if (options.LumeniteFx != null) LumeniteFxService.ValidatePackage(options.LumeniteFx, catalog);
        GameTarget? hostTarget = helper ? Dx10HostTarget(target) : null;
        var hostPaths = hostTarget == null ? null : ReShadePaths.Resolve(hostTarget, plan.Warnings, includeShaders: false);
        if (hostTarget != null)
        {
            FileSafety.EnsureGameClosed(hostTarget.Executable);
            if (paths.AddonSearchDirectories.Any(d => FileSafety.IsInside(hostTarget.Root, d)) ||
                paths.RecursiveAddonRoots.Any(d => FileSafety.IsInside(d, hostTarget.Root)))
                plan.Errors.Add("The game's AddonPath would also load host64 add-ons. Use a non-recursive game add-on path that excludes host64, then review again.");
            if (!hostPaths!.AddonSearchDirectories.Contains(hostTarget.Directory, StringComparer.OrdinalIgnoreCase))
                plan.Errors.Add("The helper's AddonPath must include its own host64 folder so the neural consumer can be found.");
            foreach (var guard in GameConfiguration.Read(hostTarget, hostPaths!.AddonSearchDirectories).Guards)
                plan.Guards[guard.Key] = guard.Value;
            plan.Warnings.Add("DirectX 10 Feeder (beta) uses a 64-bit helper and RenoDX Generic in host64. Configure depth in the game and Neural Rendering in the helper panel. DLAA at native size only; GPU and game compatibility varies.");
            if (options.Profile == "legacy")
                plan.Warnings.Add("Legacy Generic v4.7 has known neural-evaluation failures on newer NVIDIA drivers, including 616.64 and 617.14. Prefer the Standard DX10 helper build or a compatible Generic custom build.");
        }
        var configuration = GameConfiguration.Read(target, paths.AddonSearchDirectories, reShadeConfiguration.Text);
        string configPath = FileSafety.SafePath(target.Directory, "ReShade.ini");
        if (configuration.Guards[configPath] != reShadeConfiguration.OriginalHash)
            throw new IOException("ReShade.ini changed while preparing the review. Generate a new preview.");
        foreach (var guard in configuration.Guards) plan.Guards[guard.Key] = guard.Value;
        if (uplift)
        {
            plan.Warnings.Add("Enable GITC Uplift in ReShade (Home) and tick Enable. Nexus installs the add-on, its helper and the Uplift marker; look and resolution are tuned in the add-on's own tab.");
            if (options.GraphicsApi is GraphicsApi.Direct3D11 or GraphicsApi.Direct3D12)
                plan.Warnings.Add("Uplift uses the game's DLSS when it is available. Turn DLSS on in the game's graphics settings for the best motion vectors.");
            if (options.GraphicsApi == GraphicsApi.Direct3D10)
                plan.Warnings.Add("DirectX 10 games run Uplift in the game's own process. Nexus does not create the Feeder host64 helper for this family.");
        }
        if (!feeder && !uplift)
        {
            if (!options.NativeDlssConfirmed) plan.Errors.Add("Confirm that this game has a DLSS option in its graphics settings.");
            if (family == "Generic" && (options.GraphicsApi is GraphicsApi.Direct3D11 or GraphicsApi.Direct3D12) && !genericNativeHooks)
            {
                string message = "Native " + (options.GraphicsApi == GraphicsApi.Direct3D11 ? "DirectX 11" : "DirectX 12") +
                    " DLSS hooks were not identified in the selected Generic add-on. Check that the add-on supports this game and API.";
                if (consumerSource.StartsWith("custom:", StringComparison.Ordinal)) plan.Warnings.Add(message);
                else plan.Errors.Add(message);
            }
            if (options.GraphicsApi == GraphicsApi.Direct3D10)
                plan.Errors.Add("DirectX 10 uses the Feeder helper route, not native DLSS. Select ‘No’ for native DLSS support or choose the game's DX11/DX12 mode.");
            else if (options.GraphicsApi is not (GraphicsApi.Direct3D11 or GraphicsApi.Direct3D12))
                plan.Errors.Add("Select the DirectX version used by this game under Advanced.");
            if (configuration.FeederEffectEnabled == true && !options.DisableFeederEffects)
            {
                plan.CanDisableFeederEffects = true;
                plan.Errors.Add("Feeder is enabled in the active ReShade preset. Turn off Feeder for this setup before installing native DLSS.");
            }
            plan.Warnings.Add("Enable DLSS in the game's graphics settings. Add-on and driver compatibility varies by game.");
        }
        if (options.Profile != "default") plan.Warnings.Add("Custom and Legacy builds may need different in-game settings.");
        plan.Warnings.Add(installReShade
            ? $"ReShade {options.ReShade!.Version}. Single-player only; do not use with anti-cheat."
            : "Check that ReShade has full add-on support.");

        void Add(string label, string destination, string source, string hash, bool runtime = false, bool config = false)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!FileSafety.IsInside(target.Root, destination)) throw new InvalidOperationException("An installation path is outside the game root.");
            FileSafety.EnsureNoLinks(destination);
            if (Directory.Exists(destination)) throw new InvalidOperationException($"A folder occupies the destination for {label}.");
            using (var input = Open(source))
                if (!FileSafety.Hash(input).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Integrity check failed for {label}. Obtain a fresh installer or select the add-on again.");
            string? original = FileSafety.ExistingHash(destination);
            Operation action;
            string detail;
            if (original == hash) { action = Operation.Current; detail = "Matches this package"; }
            else if (original == null) { action = Operation.Install; detail = "New component"; }
            else if (config || (runtime && (label != "nvngx_dlssnr.dll" || !options.ReplaceNeuralRuntime)))
            { action = Operation.Keep; detail = config ? "Existing game settings preserved" : "Existing runtime preserved"; }
            else if (!options.ReplaceExisting)
            { action = Operation.Blocked; detail = "Enable replacement with verified backups"; }
            else { action = Operation.Replace; detail = "Original file will be backed up"; }
            plan.Files.Add(new(label, destination, action, source, hash, original, detail));
            if (action == Operation.Blocked) plan.Errors.Add($"{label} differs. To update it, enable ‘Replace existing add-ons’ under Advanced.");
        }
        if (installReShade)
        {
            Add("ReShade (dxgi.dll)", Path.Combine(target.Directory, "dxgi.dll"), "custom:" + options.ReShade!.ModulePath, options.ReShade.ModuleHash);
        }
        byte[] configBytes = System.Text.Encoding.UTF8.GetBytes(reShadeConfiguration.Text);
        using (var memory = new MemoryStream(configBytes))
        {
            string hash = FileSafety.Hash(memory);
            var action = reShadeConfiguration.OriginalHash == hash ? Operation.Current :
                reShadeConfiguration.OriginalHash == null ? Operation.Install : Operation.Replace;
            plan.Files.Add(new("ReShade.ini", configPath, action, "generated:" + Convert.ToBase64String(configBytes),
                hash, reShadeConfiguration.OriginalHash, action == Operation.Replace
                    ? "Shader paths and missing default preset repaired; other settings retained" : "Shader, texture and preset search paths"));
        }
        if (hostTarget != null)
            AddDx10Host(plan, paths, hostTarget, installHostReShade, Add);
        foreach (var component in catalog.Manifest.Components.Where(c =>
            !c.PayloadPath.StartsWith("experimental/") && !c.PayloadPath.StartsWith("legacy/") &&
            !c.PayloadPath.StartsWith("dx10/") &&
            !c.PayloadPath.StartsWith("templates/") &&
            !catalog.IsSelectablePayload(c)))
        {
            string relative = component.TargetPath;
            if (!feeder && relative != "nvngx_dlssnr.dll" && !relative.StartsWith("reshade-shaders/")) continue;
            if (helper && relative == "dlss5-feed.addon64") continue;
            if (uplift && relative.StartsWith("reshade-shaders/Shaders/DLSS5_Feed", StringComparison.OrdinalIgnoreCase)) continue;
            if (relative.Length == 0) throw new InvalidOperationException("A package destination is missing.");
            string destination;
            if (relative.StartsWith("reshade-shaders/"))
                destination = ShaderDestination(paths, relative);
            else if (relative.EndsWith(".addon64") || relative == "dlss5-feed.cfg") destination = FileSafety.SafePath(paths.Addons, relative);
            else destination = FileSafety.SafePath(helper && (relative is "nvngx_dlss.dll" or "nvngx_dlssnr.dll") ? hostTarget!.Directory : target.Directory, relative);
            string source = "payload/" + component.PayloadPath;
            if (component.Source == LumeniteFxService.SourceName)
            {
                string file = options.LumeniteFx == null ? destination : LumeniteFxService.ResolvePath(options.LumeniteFx, component);
                if (!File.Exists(file)) throw new InvalidOperationException("LumeniteFX is missing. Download it before reviewing this setup.");
                FileSafety.EnsureNoLinks(file);
                source = "custom:" + file;
            }
            else if (component.Source.Length != 0) throw new InvalidOperationException("Unknown component source: " + component.Source);
            Add(Path.GetFileName(relative), destination, source, component.Sha256,
                relative is "nvngx_dlss.dll" or "nvngx_dlssnr.dll", relative == "dlss5-feed.cfg");
        }
        Add("nvngx_dlssnr.dll", FileSafety.SafePath(hostTarget?.Directory ?? RuntimeDirectory(target, options, family), "nvngx_dlssnr.dll"),
            "payload/" + runtimeComponent.PayloadPath, runtimeComponent.Sha256, runtime: true);
        var runtimeFile = plan.Files[^1];
        plan.Files[^1] = runtimeFile with { Detail = runtimeFile.Detail + "; selected: " + plan.NeuralRuntimeLabel };
        if (runtimeFile.Action == Operation.Keep)
            plan.Warnings.Add("The existing neural runtime will be kept; the selected " + plan.NeuralRuntimeLabel +
                " will not be installed. Enable ‘Replace existing add-ons’ and ‘Also replace the neural runtime’ to change it.");
        string consumerDirectory = hostTarget?.Directory ?? paths.Addons;
        Add(consumerTarget, FileSafety.SafePath(consumerDirectory, consumerTarget), consumerSource, consumerHash);
        plan.Files[^1] = plan.Files[^1] with { Detail = plan.Files[^1].Detail + "; selected: " + plan.AddonLabel };
        if (uplift)
        {
            foreach (var companion in catalog.Companions(family).Where(c => c.Scope != "addons" || c.TargetPath != consumerTarget))
            {
                var component = catalog.GetComponent(companion.PayloadPath);
                string destination = FileSafety.SafePath(companion.Scope switch
                {
                    "addons" => consumerDirectory,
                    "shaders" => paths.Shaders,
                    _ => target.Directory
                }, companion.TargetPath);
                string label = companion.Label.Length == 0 ? Path.GetFileName(companion.TargetPath) : companion.Label;
                Add(label, destination, "payload/" + component.PayloadPath, component.Sha256);
            }
        }
        if (feeder) Add(PresetName, FileSafety.SafePath(target.Directory, PresetName), "templates/" + PresetName, catalog.VerifyPreset());
        else
        {
            // A family may supply its own preset; otherwise native setups start with every effect off.
            byte[] preset = System.Text.Encoding.UTF8.GetBytes(
                catalog.Family(family).Preset is { Length: > 0 } familyPreset ? familyPreset : ReShadeSetup.NativePreset);
            using var memory = new MemoryStream(preset);
            Add(PresetName, FileSafety.SafePath(target.Directory, PresetName), "generated:" + Convert.ToBase64String(preset), FileSafety.Hash(memory), config: true);
        }
        if (!feeder && configuration.FeederEffectEnabled == true && options.DisableFeederEffects)
        {
            var migration = NativePresetMigration.Prepare(target, configuration);
            int existing = plan.Files.FindIndex(f => f.Destination.Equals(migration.Destination, StringComparison.OrdinalIgnoreCase));
            if (existing < 0) plan.Files.Add(migration); else plan.Files[existing] = migration;
        }
        var addonDirs = paths.AddonSearchDirectories.Append(target.Directory)
            .Concat(hostPaths?.AddonSearchDirectories ?? []).Distinct(StringComparer.OrdinalIgnoreCase);
        // Companion files of the family being replaced are retired, so switching families leaves no
        // stale helper or marker shader behind in a folder ReShade still loads.
        var staleCompanions = catalog.Manifest.AddonFamilies.Where(f => !f.Name.Equals(family, StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => f.Companions)
            .GroupBy(c => c.Scope + "/" + c.TargetPath, StringComparer.OrdinalIgnoreCase)
            .Where(g => !catalog.Companions(family).Any(c =>
                c.Scope.Equals(g.First().Scope, StringComparison.OrdinalIgnoreCase) &&
                c.TargetPath.Equals(g.First().TargetPath, StringComparison.OrdinalIgnoreCase)))
            .Select(g => g.First())
            .ToArray();
        foreach (string directory in addonDirs)
        {
            if (!Directory.Exists(directory)) continue;
            foreach (string addon in Directory.GetFiles(directory, "*.addon64"))
            {
                FileSafety.EnsureNoLinks(addon);
                string name = Path.GetFileName(addon);
                bool neural = AddonFamilies.IsNeuralAddon(name);
                bool activeDestination = addon.Equals(FileSafety.SafePath(consumerDirectory, consumerTarget), StringComparison.OrdinalIgnoreCase);
                // A file named like another family's add-on is a family switch; an unrecognized
                // neural name is an unrelated duplicate the user must resolve themselves.
                bool knownFamilyName = AddonFamilies.All.Any(f =>
                    AddonFamilies.AddonFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase));
                bool feed = name.Equals("dlss5-feed.addon64", StringComparison.OrdinalIgnoreCase);
                bool feedHelper = name.Equals("dlss5-feed-helper.addon64", StringComparison.OrdinalIgnoreCase);
                bool activeHelper = helper && addon.Equals(FileSafety.SafePath(paths.Addons, "dlss5-feed-helper.addon64"), StringComparison.OrdinalIgnoreCase);
                if ((knownFamilyName && !activeDestination) ||
                    (feed && (!feeder || helper)) || (feedHelper && !helper))
                {
                    plan.Files.Add(new(name, addon, options.ReplaceExisting ? Operation.Retire : Operation.Blocked, null, null,
                        FileSafety.Hash(addon), "Previous neural add-on; retained in the backup"));
                    if (!options.ReplaceExisting) plan.Errors.Add("A different setup is installed. Enable ‘Replace existing add-ons’ to back up and remove it.");
                }
                else if (ConflictingAddons.Contains(name) || (neural && !activeDestination) ||
                    (feed && !addon.Equals(FileSafety.SafePath(paths.Addons, name), StringComparison.OrdinalIgnoreCase)))
                    plan.Errors.Add($"Conflicting add-on found: {addon}. Disable or remove the duplicate before installing.");
            }
        }
        foreach (var companion in staleCompanions)
        {
            string directory = companion.Scope switch { "addons" => consumerDirectory, "shaders" => paths.Shaders, _ => target.Directory };
            if (!Directory.Exists(directory)) continue;
            string stale = FileSafety.SafePath(directory, companion.TargetPath);
            if (!File.Exists(stale)) continue;
            plan.Files.Add(new(Path.GetFileName(stale), stale, options.ReplaceExisting ? Operation.Retire : Operation.Blocked, null, null,
                FileSafety.Hash(stale), "Companion of a previously selected add-on; retained in the backup"));
            if (!options.ReplaceExisting) plan.Errors.Add("Another add-on family left files behind. Enable ‘Replace existing add-ons’ to back up and remove them.");
        }
        // A family that keeps its neural runtime in its own folder must not leave that copy behind,
        // where nothing loads it but it still occupies a full runtime's worth of disk.
        if (!helper)
            foreach (var previous in catalog.Manifest.AddonFamilies.Where(f => f.RuntimeFolder.Length != 0))
            {
                string stale = FileSafety.SafePath(FileSafety.SafePath(paths.Addons, previous.RuntimeFolder), "nvngx_dlssnr.dll");
                if (plan.Files.Any(f => f.Destination.Equals(stale, StringComparison.OrdinalIgnoreCase))) continue;
                if (!File.Exists(stale)) continue;
                plan.Files.Add(new("nvngx_dlssnr.dll", stale, options.ReplaceExisting ? Operation.Retire : Operation.Blocked, null, null,
                    FileSafety.Hash(stale), "Neural runtime of a previously selected add-on; retained in the backup"));
                if (!options.ReplaceExisting) plan.Errors.Add("A previous add-on left its neural runtime behind. Enable ‘Replace existing add-ons’ to back up and remove it.");
            }
        if (plan.Files.Select(f => f.Destination).Distinct(StringComparer.OrdinalIgnoreCase).Count() != plan.Files.Count)
            throw new InvalidOperationException("Two components map to the same destination. Review the ReShade search paths.");
        foreach (var guard in target.Proxies.Concat(GraphicsProxyNames.Select(n => Path.Combine(target.Directory, n)))
                     .Append(target.Executable).Append(Path.Combine(target.Directory, "ReShade.ini")))
        { FileSafety.EnsureNoLinks(guard); plan.Guards[guard] = FileSafety.ExistingHash(guard); }
        if (hostTarget != null)
            foreach (string guard in HostProxyNames.Select(n => Path.Combine(hostTarget.Directory, n)).Append(hostTarget.Executable))
            { FileSafety.EnsureNoLinks(guard); plan.Guards[guard] = FileSafety.ExistingHash(guard); }
        return plan;
    }

    private Stream Open(string source) => source.StartsWith("custom:", StringComparison.Ordinal)
        ? File.OpenRead(source[7..]) : source.StartsWith("generated:", StringComparison.Ordinal)
        ? new MemoryStream(Convert.FromBase64String(source[10..]), false) : catalog.OpenSource(source);

    public InstallResult Install(InstallPlan plan, IProgress<string>? progress = null, CancellationToken cancellation = default)
    {
        if (!plan.CanInstall) throw new InvalidOperationException("Resolve the review items before installing.");
        // Rebuild the plan so file changes, duplicate add-ons and configuration edits cannot silently invalidate a preview.
        var fresh = BuildPlan(plan.Target, plan.Options, cancellation);
        if (!fresh.CanInstall || !fresh.Files.SequenceEqual(plan.Files) ||
            plan.Guards.Any(g => FileSafety.ExistingHash(g.Key) != g.Value))
            throw new InvalidOperationException("The game folder or package changed after review. Generate a new preview before installing.");
        var changes = plan.Files.Where(f => f.ChangesFile).ToArray();
        if (changes.Length == 0) return new(0, null, plan.Files.Count(f => f.Action is Operation.Current or Operation.Keep));
        var backup = FileSafety.SafePath(plan.Target.Directory,
            "DLSS-Nexus-Backups/" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        var receipt = new InstallReceipt { GameRoot = plan.Target.Root, Executable = plan.Target.Executable,
            Route = plan.Options.Route, GraphicsApi = plan.Options.GraphicsApi,
            AddonBuildId = plan.AddonBuildId, NeuralRuntimeBuildId = plan.NeuralRuntimeBuildId };
        string receiptPath = Path.Combine(backup, "installation.json");
        Dictionary<string, string> stages = new(StringComparer.OrdinalIgnoreCase);
        List<PlannedFile> applied = [];
        void SaveReceipt() => File.WriteAllText(receiptPath, JsonSerializer.Serialize(receipt, JsonSettings.Options));
        try
        {
            Directory.CreateDirectory(backup);
            for (int i = 0; i < changes.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var file = changes[i];
                progress?.Report($"Preparing {file.Component}");
                string? copy = null;
                if (file.OriginalHash != null)
                {
                    // A backup must not remain loadable through a recursive ReShade add-on search path.
                    copy = Path.Combine(backup, "originals", Path.GetRelativePath(plan.Target.Root, file.Destination) + ".backup");
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Copy(file.Destination, copy, false);
                    if (FileSafety.Hash(copy) != file.OriginalHash) throw new IOException("A file changed while its backup was being created. Review the installation again.");
                }
                if (file.Action != Operation.Retire)
                {
                    string stage = Path.Combine(backup, "staging", i.ToString());
                    Directory.CreateDirectory(Path.GetDirectoryName(stage)!);
                    using (var source = Open(file.Source!))
                    using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None)) source.CopyTo(output);
                    if (FileSafety.Hash(stage) != file.ExpectedHash) throw new IOException($"Integrity check failed for {file.Component}. Installation was not applied.");
                    stages[file.Destination] = stage;
                }
                receipt.Files.Add(new(file.Destination, file.OriginalHash, file.ExpectedHash, copy == null ? null : Path.GetRelativePath(backup, copy)));
            }
            receipt.Status = "Prepared"; SaveReceipt();
            cancellation.ThrowIfCancellationRequested();
            var preparedReview = BuildPlan(plan.Target, plan.Options, cancellation);
            if (!preparedReview.CanInstall || !preparedReview.Files.SequenceEqual(plan.Files))
                throw new IOException("Components or active add-ons changed during preparation. Generate a new preview.");
            FileSafety.EnsureGameClosed(plan.Target.Executable);
            foreach (var file in plan.Files)
            {
                FileSafety.EnsureNoLinks(file.Destination);
                if (FileSafety.ExistingHash(file.Destination) != file.OriginalHash)
                    throw new IOException("The game folder changed during preparation. Generate a new preview.");
            }
            foreach (var guard in plan.Guards)
                if (FileSafety.ExistingHash(guard.Key) != guard.Value) throw new IOException("The game configuration changed during preparation. Generate a new preview.");
            receipt.Status = "Installing"; SaveReceipt();
            // Once changes start, finish or roll back as one operation; cancellation is intentionally deferred.
            foreach (var file in changes.OrderBy(f => f.Action == Operation.Retire ? 1 : 0))
            {
                progress?.Report($"Installing {file.Component}");
                FileSafety.EnsureNoLinks(file.Destination);
                if (file.Action == Operation.Retire) File.Delete(file.Destination);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file.Destination)!);
                    // The staged file is on the same volume as the destination, avoiding partially copied DLLs.
                    File.Move(stages[file.Destination], file.Destination, file.OriginalHash != null);
                }
                applied.Add(file);
                if (FileSafety.ExistingHash(file.Destination) != file.ExpectedHash) throw new IOException($"Installation verification failed for {file.Component}.");
            }
            // Completion is reported only after checking every selected file, including protected originals.
            foreach (var file in plan.Files)
                if (FileSafety.ExistingHash(file.Destination) != (file.Action == Operation.Keep ? file.OriginalHash : file.ExpectedHash))
                    throw new IOException($"Final file verification failed for {file.Component}.");
            foreach (var guard in plan.Guards.Where(g => !plan.Files.Any(f => f.Destination.Equals(g.Key, StringComparison.OrdinalIgnoreCase) && f.ChangesFile)))
                if (FileSafety.ExistingHash(guard.Key) != guard.Value) throw new IOException("A protected game file changed during installation.");
            receipt.Status = "Complete"; SaveReceipt();
            if (Directory.Exists(Path.Combine(backup, "staging"))) Directory.Delete(Path.Combine(backup, "staging"), true);
            progress?.Report("Installation complete. Original files and the installation receipt are retained in the backup folder.");
            return new(changes.Length, backup, plan.Files.Count(f => f.Action != Operation.Retire));
        }
        catch (Exception failure)
        {
            List<string> recoveryErrors = [];
            foreach (var file in applied.AsEnumerable().Reverse())
            {
                try
                {
                    FileSafety.EnsureNoLinks(file.Destination);
                    if (FileSafety.ExistingHash(file.Destination) != file.ExpectedHash)
                        throw new IOException("The file changed outside this installation; automatic recovery will not overwrite it.");
                    var entry = receipt.Files.Single(e => e.Destination == file.Destination);
                    if (entry.BackupFile != null)
                    {
                        string original = FileSafety.SafePath(backup, entry.BackupFile);
                        if (FileSafety.Hash(original) != entry.OriginalHash) throw new IOException("Backup verification failed.");
                        File.Copy(original, file.Destination, true);
                    }
                    else File.Delete(file.Destination);
                    if (FileSafety.ExistingHash(file.Destination) != file.OriginalHash) throw new IOException("Recovery verification failed.");
                }
                catch (Exception ex) { recoveryErrors.Add($"{file.Component}: {ex.Message}"); }
            }
            receipt.Status = recoveryErrors.Count == 0 ? "Rolled back" : "Recovery required";
            if (Directory.Exists(backup)) SaveReceipt();
            throw new IOException(recoveryErrors.Count == 0
                ? $"Installation stopped. Any applied file changes were rolled back. {failure.Message}"
                : $"Installation stopped; manual recovery is required. Backups: {backup}. {string.Join("; ", recoveryErrors)}", failure);
        }
    }
}