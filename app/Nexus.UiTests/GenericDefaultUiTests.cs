using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Nexus;
using Nexus.Core;

internal static partial class Program
{
    private static void CheckGenericDefaultAndCustom(string output)
    {
        string work = Path.Combine(output, "generic-ui"), game = Path.Combine(work, "game"); Directory.CreateDirectory(game);
        string exe = Path.Combine(game, "Game.exe"), custom = Path.Combine(work, "custom.addon64");
        File.WriteAllBytes(exe, SyntheticCatalog.Pe("game")); File.WriteAllBytes(Path.Combine(game, "dxgi.dll"), SyntheticCatalog.Pe("ReShade"));
        byte[] generic = SyntheticCatalog.Pe("NRGlobalTone\0NVSDK_NGX_D3D11_CreateFeature\0NVSDK_NGX_D3D11_EvaluateFeature\0NVSDK_NGX_D3D12_CreateFeature\0NVSDK_NGX_D3D12_EvaluateFeature\0");
        File.WriteAllBytes(custom, generic);
        var original = SyntheticCatalog.Create(versionChoices: true);
        using var stream = new MemoryStream(generic);
        const string payload = "versions/generic.addon64";
        original.Manifest.Components.Add(new() { PayloadPath = payload, TargetPath = "renodx-dlss5.addon64", Sha256 = FileSafety.Hash(stream), Version = "10.8.0" });
        original.Manifest.ConsumerSelections["default"] = new() { PayloadPath = payload, TargetPath = "renodx-dlss5.addon64", Family = "Generic" };
        original.Manifest.ConsumerSelections["dx10"] = new() { PayloadPath = payload, TargetPath = "renodx-dlss5.addon64", Family = "Generic" };
        original.Manifest.AddonBuilds.Add(new() { Id = "generic-current", Profile = "default", Label = "Generic 10.8", PayloadPath = payload, TargetPath = "renodx-dlss5.addon64", Family = "Generic" });
        original.Manifest.AddonBuilds.Add(new() { Id = "generic-current-dx10", Profile = "dx10", Label = "Generic 10.8 DX10", PayloadPath = payload, TargetPath = "renodx-dlss5.addon64", Family = "Generic" });
        var catalog = new BundleCatalog(original.Manifest, key => key == "payload/" + payload ? new MemoryStream(generic, false) : original.OpenSource(key));
        var store = new GameLibraryStore(Path.Combine(work, "state", "library.json"));
        var window = new MainWindow(catalog, new ReShadeService(Path.Combine(work, "cache"), new HttpClient(new FixtureDownloads(null))),
            _ => new GameLibraryResult([], []), store, _ => throw new InvalidOperationException("Fixture launch disabled."));
        T C<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        void Done() => Wait(() => C<ProgressBar>("BusyBar").Visibility == Visibility.Collapsed);
        InstallPlan Plan() => (InstallPlan)typeof(MainWindow).GetField("plan", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        var versions = C<ComboBox>("AddonVersionBox"); var profiles = C<ComboBox>("ProfileBox");
        string? Id() => (versions.SelectedItem as ComboBoxItem)?.Tag as string;
        Check(versions.Items.Count == 3 && Id() == "generic-current" && ((ComboBoxItem)profiles.Items[0]).Content.ToString()!.Contains("Generic"),
            "New Generic default appears alongside both earlier ShortFuse builds");
        Click(C<Button>("ManualModeButton")); C<TextBox>("GamePathBox").Text = exe; Click(C<Button>("ScanButton")); Done();
        Click(C<Button>("WizardNextButton")); Done(); C<ComboBox>("RouteBox").SelectedIndex = 1; C<ComboBox>("ApiBox").SelectedIndex = 1;
        Click(C<Button>("WizardNextButton")); Done();
        Check(Plan().CanInstall && Plan().Family == "Generic" && Plan().AddonBuildId == "generic-current" &&
            !Plan().Files.Any(f => f.Component == "dlss5-feed.addon64"), "Default native DX11 Review uses Generic without Feeder");
        Check(C<TextBlock>("ReviewSummaryText").Text.Contains("Generic 10.8"), "Review names the new Generic default");
        Click(C<Button>("WizardBackButton")); profiles.SelectedIndex = 1;
        typeof(MainWindow).GetField("experimentalAddon", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, custom);
        Click(C<Button>("WizardNextButton")); Done();
        Check(Plan().CanInstall && Plan().Family == "Generic" && Plan().Options.ExperimentalAddon == custom &&
            !Plan().Files.Any(f => f.Component == "dlss5-feed.addon64"), "Custom Generic is available for native DLSS without Feeder");
        Click(C<Button>("WizardBackButton")); File.WriteAllBytes(custom, SyntheticCatalog.Pe("NRGlobalTone\0"));
        Click(C<Button>("WizardNextButton")); Done();
        Check(Plan().CanInstall && C<TextBlock>("ReviewText").Text.Contains("hooks were not identified") &&
            C<Button>("InstallButton").IsEnabled, "Custom native add-ons with unrecognized hooks show an advisory without requiring Feeder");
        Click(C<Button>("WizardBackButton")); File.WriteAllBytes(custom, generic);
        Click(C<Button>("WizardNextButton")); Done();
        var result = new InstallerEngine(catalog).Install(Plan());
        var finish = window.FinishInstallationAsync(Plan(), result); Wait(() => finish.IsCompleted); finish.GetAwaiter().GetResult();
        Check(C<TextBlock>("CompletionStepsText").Text.Contains("RenoDX Generic panel") && !C<TextBlock>("CompletionStepsText").Text.Contains("ShortFuse panel"),
            "Native completion directs Generic users to the correct panel");
        Click(C<Button>("AnotherGameButton"));
        File.Delete(Path.Combine(game, "renodx-dlss5.addon64"));
        using (var old = original.OpenSource("payload/versions/shortfuse-20261003/renodx-dlss.addon64"))
        using (var saved = File.Create(Path.Combine(game, "renodx-dlss.addon64"))) old.CopyTo(saved);
        Click(C<Button>("ManualModeButton")); C<TextBox>("GamePathBox").Text = exe;
        Click(C<Button>("ScanButton")); Done(); Click(C<Button>("WizardNextButton")); Done();
        Check(Id() == "shortfuse-20261003", "A recognized older ShortFuse remains selected when reopening under the new Generic default");
        C<ComboBox>("RouteBox").SelectedIndex = 2; C<ComboBox>("ApiBox").SelectedIndex = 3;
        Check(versions.Items.Count == 2 && Id() == "generic-current-dx10", "DX10 selects new Generic by default and keeps the earlier Generic available");
        window.Close();
    }
}
