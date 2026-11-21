using System.Net;
using System.Text;
using Nexus.Core;

internal static class LumeniteFxTests
{
    public static void Run(string root, BundleCatalog original, Action<bool, string> check)
    {
        string work = Path.Combine(root, "lumenite-download"); Directory.CreateDirectory(work);
        string[] paths = ["Shaders/lumenite_Kernel.fx", "Shaders/include/lumenite_Compute.fxh", "Shaders/include/lumenite_Helpers.fxh", "Shaders/include/lumenite_Projections.fxh", "Textures/lumenite_bluenoise256.png"];
        var data = paths.ToDictionary(p => p, p => Encoding.UTF8.GetBytes("upstream fixture " + p));
        var manifest = new BundleManifest
        {
            BundleVersion = original.Manifest.BundleVersion,
            ConsumerSelections = original.Manifest.ConsumerSelections,
            Components = original.Manifest.Components.Where(c => !c.TargetPath.Contains("lumenite_", StringComparison.OrdinalIgnoreCase)).ToList()
        };
        foreach (var pair in data)
        {
            using var bytes = new MemoryStream(pair.Value, false);
            manifest.Components.Add(new Component { PayloadPath = "reshade-shaders/" + pair.Key, TargetPath = "reshade-shaders/" + pair.Key, Sha256 = FileSafety.Hash(bytes), Source = LumeniteFxService.SourceName });
        }
        var catalog = new BundleCatalog(manifest, original.OpenSource);
        void Reject(Action action, string label)
        {
            try { action(); } catch (Exception) { check(true, label); return; }
            check(false, label);
        }
        check(catalog.VerifyAll() == manifest.Components.Count - 5, "Package verification excludes five upstream LumeniteFX downloads");
        var handler = new FixtureHandler(data); var service = new LumeniteFxService(Path.Combine(work, "cache"), new HttpClient(handler));
        var package = service.AcquireAsync(catalog).GetAwaiter().GetResult();
        check(handler.Requests == 5 && handler.Urls.All(u => u.StartsWith("https://raw.githubusercontent.com/umar-afzaal/LumeniteFX/" + LumeniteFxService.Revision + "/", StringComparison.Ordinal)), "LumeniteFX downloads all five files from the pinned author revision");
        LumeniteFxService.ValidatePackage(package, catalog);
        check(manifest.Components.Where(c => c.Source == LumeniteFxService.SourceName).All(c => FileSafety.Hash(LumeniteFxService.ResolvePath(package, c)) == c.Sha256), "Downloaded shaders and texture match the expected hashes");
        handler.Offline = true;
        check(service.AcquireAsync(catalog).GetAwaiter().GetResult() == package && handler.Requests == 5, "Verified cache works offline without contacting the network");
        string game = Path.Combine(work, "game"); Directory.CreateDirectory(game);
        string exe = Path.Combine(game, "Game.exe"), proxy = Path.Combine(game, "dxgi.dll");
        File.WriteAllBytes(exe, Pe("game")); File.WriteAllBytes(proxy, Pe("ReShade"));
        var target = new GameTarget(game, game, exe, [proxy]); var engine = new InstallerEngine(catalog);
        var options = new InstallOptions(Route: SetupRoute.Feeder, GraphicsApi: GraphicsApi.Direct3D12);
        check(engine.NeedsLumeniteFxPackage(target, options), "Missing LumeniteFX triggers acquisition");
        Reject(() => engine.BuildPlan(target, options), "Missing upstream files cannot be installed without a verified package");
        var before = Snapshot(game);
        var plan = engine.BuildPlan(target, options with { LumeniteFx = package });
        check(plan.CanInstall && Same(before, Snapshot(game)) && plan.Files.Count(f => f.Source?.StartsWith("custom:", StringComparison.Ordinal) == true) == 5, "Review includes downloaded files without modifying the game");
        var installed = engine.Install(plan);
        check(installed.FilesChanged > 0 && manifest.Components.Where(c => c.Source == LumeniteFxService.SourceName).All(c => FileSafety.Hash(Path.Combine(game, c.TargetPath.Replace('/', Path.DirectorySeparatorChar))) == c.Sha256), "Installation deploys the verified LumeniteFX files");
        check(!engine.NeedsLumeniteFxPackage(target, options), "Already installed matching upstream assets need no download");
        before = Snapshot(game);
        check(engine.Install(engine.BuildPlan(target, options)).FilesChanged == 0 && Same(before, Snapshot(game)), "Matching installed assets support offline idempotent verification");
        string installedKernel = Path.Combine(game, "reshade-shaders", "Shaders", "lumenite_Kernel.fx");
        File.WriteAllText(installedKernel, "customized kernel");
        string customHash = FileSafety.Hash(installedKernel);
        var blocked = engine.BuildPlan(target, options with { LumeniteFx = package });
        check(!blocked.CanInstall && blocked.Files.Single(f => f.Destination == installedKernel).Action == Operation.Blocked,
            "A differing existing LumeniteFX shader requires replacement approval");
        var updated = engine.Install(engine.BuildPlan(target, options with { LumeniteFx = package, ReplaceExisting = true }));
        string backup = Directory.GetFiles(updated.BackupDirectory!, "lumenite_Kernel.fx.backup", SearchOption.AllDirectories).Single();
        check(FileSafety.Hash(backup) == customHash && FileSafety.Hash(installedKernel) == manifest.Components.Single(c => c.TargetPath.EndsWith("lumenite_Kernel.fx")).Sha256,
            "Approved shader replacement backs up the original and installs verified upstream bytes");
        string cachedKernel = LumeniteFxService.ResolvePath(package, manifest.Components.Single(c => c.TargetPath.EndsWith("lumenite_Kernel.fx")));
        File.WriteAllText(cachedKernel, "tampered");
        check(service.FindCached(catalog) == null, "Tampered LumeniteFX cache is rejected");
        Reject(() => service.AcquireAsync(catalog).GetAwaiter().GetResult(), "Offline acquisition refuses a tampered cache");
        Reject(() => engine.BuildPlan(target, options with { LumeniteFx = package }), "Tampered cache cannot enter a review");
        handler.Offline = false;
        var replacement = service.AcquireAsync(catalog).GetAwaiter().GetResult();
        check(replacement != package && handler.Requests == 10, "Corrupted cache is replaced by a newly downloaded verified entry");
        var stale = engine.BuildPlan(target, options with { LumeniteFx = replacement });
        File.WriteAllText(LumeniteFxService.ResolvePath(replacement, manifest.Components.Single(c => c.TargetPath.EndsWith("lumenite_Kernel.fx"))), "changed after review");
        before = Snapshot(game);
        Reject(() => engine.Install(stale), "Changed LumeniteFX cache invalidates the reviewed plan");
        check(Same(before, Snapshot(game)), "Stale LumeniteFX data cannot modify game files");
        var badHandler = new FixtureHandler(data) { Corrupt = true };
        var bad = new LumeniteFxService(Path.Combine(work, "bad-cache"), new HttpClient(badHandler));
        Reject(() => bad.AcquireAsync(catalog).GetAwaiter().GetResult(), "Unexpected upstream bytes are rejected");
        check(bad.FindCached(catalog) == null, "Failed downloads never become usable cache records");
        var redirect = new LumeniteFxService(Path.Combine(work, "redirect-cache"), new HttpClient(new FixtureHandler(data) { Redirect = true }));
        Reject(() => redirect.AcquireAsync(catalog).GetAwaiter().GetResult(), "Unexpected redirected downloads are rejected");
        var oversized = new LumeniteFxService(Path.Combine(work, "oversized-cache"), new HttpClient(new FixtureHandler(data) { Oversized = true }));
        Reject(() => oversized.AcquireAsync(catalog).GetAwaiter().GetResult(), "Oversized downloads are rejected before caching");
        using (var cancel = new CancellationTokenSource())
        {
            cancel.Cancel(); Reject(() => service.AcquireAsync(catalog, cancellation: cancel.Token).GetAwaiter().GetResult(), "LumeniteFX acquisition respects cancellation");
        }
        manifest.Components.Remove(manifest.Components.Single(c => c.TargetPath.EndsWith("lumenite_Kernel.fx")));
        Reject(() => catalog.VerifyAll(), "Incomplete external shader catalogs are rejected");
    }

    private static Dictionary<string, string> Snapshot(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .Where(p => !FileSafety.IsInside(Path.Combine(root, "DLSS-Nexus-Backups"), p)).ToDictionary(p => p, FileSafety.Hash);
    private static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) => a.Count == b.Count && a.All(p => b.GetValueOrDefault(p.Key) == p.Value);
    private static byte[] Pe(string marker)
    {
        byte[] bytes = new byte[1024]; bytes[0] = 0x4d; bytes[1] = 0x5a;
        BitConverter.GetBytes(128).CopyTo(bytes, 60); BitConverter.GetBytes(0x00004550u).CopyTo(bytes, 128);
        BitConverter.GetBytes((ushort)0x8664).CopyTo(bytes, 132); Encoding.ASCII.GetBytes(marker).CopyTo(bytes, 160); return bytes;
    }
    private sealed class FixtureHandler(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public bool Offline, Corrupt, Redirect, Oversized;
        public int Requests;
        public List<string> Urls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Offline) throw new HttpRequestException("offline fixture");
            Requests++; Urls.Add(request.RequestUri!.AbsoluteUri);
            string marker = "/" + LumeniteFxService.Revision + "/";
            string path = request.RequestUri.AbsolutePath[(request.RequestUri.AbsolutePath.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..];
            if (Redirect) request.RequestUri = new Uri("https://example.com/unsafe");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(Oversized ? new byte[4 * 1024 * 1024 + 1] : Corrupt ? Encoding.UTF8.GetBytes("corrupted") : files[path])
            });
        }
    }
}
