using System.Net.Http;

namespace Nexus.Core;

public sealed record LumeniteFxPackage(string Revision, string Directory);

public sealed class LumeniteFxService
{
    public const string SourceName = "lumenitefx";
    public const string Revision = "76fa3e4d601c97e9bc63f119c01405b7b9938885";
    private const int MaximumFileBytes = 4 * 1024 * 1024;
    private const string Prefix = "reshade-shaders/";
    private static readonly string[] Paths =
    [
        "Shaders/lumenite_Kernel.fx",
        "Shaders/include/lumenite_Compute.fxh",
        "Shaders/include/lumenite_Helpers.fxh",
        "Shaders/include/lumenite_Projections.fxh",
        "Textures/lumenite_bluenoise256.png"
    ];
    private readonly string cache;
    private readonly HttpClient client;
    private readonly SemaphoreSlim gate = new(1, 1);

    public static string DefaultCache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DLSS-Nexus", "Cache", "LumeniteFX");

    public LumeniteFxService(string? cacheDirectory = null, HttpClient? httpClient = null)
    {
        cache = Path.GetFullPath(cacheDirectory ?? DefaultCache);
        client = httpClient ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(45) };
    }

    public static IReadOnlyList<Component> ValidateCatalog(BundleCatalog catalog)
    {
        var entries = catalog.Manifest.Components.Where(c => c.Source == SourceName).ToArray();
        if (entries.Length == 0) return entries;
        if (entries.Length != Paths.Length) throw new InvalidDataException("The LumeniteFX catalog is incomplete.");
        foreach (string path in Paths)
        {
            var matches = entries.Where(c => c.PayloadPath == Prefix + path && c.TargetPath == Prefix + path).ToArray();
            if (matches.Length != 1 || matches[0].Sha256.Length != 64 || !matches[0].Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("The LumeniteFX catalog contains invalid paths or checksums.");
        }
        return entries;
    }

    public static string ResolvePath(LumeniteFxPackage package, Component component)
    {
        if (package.Revision != Revision || component.Source != SourceName || !component.PayloadPath.StartsWith(Prefix, StringComparison.Ordinal) ||
            !Paths.Contains(component.PayloadPath[Prefix.Length..], StringComparer.Ordinal) ||
            component.TargetPath != component.PayloadPath)
            throw new InvalidDataException("Invalid LumeniteFX package or component.");
        return FileSafety.SafePath(package.Directory, component.PayloadPath[Prefix.Length..]);
    }

    public static void ValidatePackage(LumeniteFxPackage package, BundleCatalog catalog)
    {
        var entries = ValidateCatalog(catalog);
        if (package.Revision != Revision || entries.Count != Paths.Length) throw new InvalidDataException("Invalid LumeniteFX cache entry.");
        FileSafety.EnsureNoLinks(package.Directory);
        foreach (var component in entries)
        {
            string path = ResolvePath(package, component);
            if (!File.Exists(path) || new FileInfo(path).Length > MaximumFileBytes ||
                !FileSafety.Hash(path).Equals(component.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Cached LumeniteFX files failed verification. Download them again.");
        }
    }

    public LumeniteFxPackage? FindCached(BundleCatalog catalog)
    {
        var entries = ValidateCatalog(catalog);
        if (entries.Count == 0) return null;
        string versionRoot = Path.Combine(cache, Revision);
        FileSafety.EnsureNoLinks(versionRoot);
        if (!Directory.Exists(versionRoot)) return null;
        foreach (string directory in Directory.EnumerateDirectories(versionRoot).OrderByDescending(d => d).Take(100))
        {
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
                var package = new LumeniteFxPackage(Revision, directory);
                ValidatePackage(package, catalog);
                return package;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }
        }
        return null;
    }

    public async Task<LumeniteFxPackage> AcquireAsync(BundleCatalog catalog, IProgress<string>? progress = null, CancellationToken cancellation = default)
    {
        await gate.WaitAsync(cancellation);
        try
        {
            var entries = ValidateCatalog(catalog);
            if (entries.Count == 0) throw new InvalidOperationException("This package does not use externally downloaded LumeniteFX files.");
            var existing = FindCached(catalog);
            if (existing != null) { progress?.Report("Using verified cached LumeniteFX."); return existing; }
            progress?.Report("Downloading LumeniteFX from its original repository…");
            var downloaded = new List<(Component Component, byte[] Bytes)>();
            foreach (var component in entries)
            {
                cancellation.ThrowIfCancellationRequested();
                string relative = component.PayloadPath[Prefix.Length..];
                string url = $"https://raw.githubusercontent.com/umar-afzaal/LumeniteFX/{Revision}/{relative}";
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellation);
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage?.RequestUri?.AbsoluteUri != url || response.Content.Headers.ContentLength > MaximumFileBytes)
                    throw new InvalidDataException("Unexpected LumeniteFX download address or size.");
                using var input = await response.Content.ReadAsStreamAsync(cancellation);
                using var output = new MemoryStream();
                byte[] buffer = new byte[65536]; int count;
                while ((count = await input.ReadAsync(buffer, cancellation)) != 0)
                {
                    if (output.Length + count > MaximumFileBytes) throw new InvalidDataException("A LumeniteFX file exceeds the download limit.");
                    output.Write(buffer, 0, count);
                }
                byte[] bytes = output.ToArray();
                using var check = new MemoryStream(bytes, false);
                if (!FileSafety.Hash(check).Equals(component.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("LumeniteFX verification failed for " + Path.GetFileName(relative) + ".");
                downloaded.Add((component, bytes));
            }
            string versionRoot = FileSafety.SafePath(cache, Revision);
            string directory = FileSafety.SafePath(versionRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var package = new LumeniteFxPackage(Revision, directory);
            foreach (var (component, bytes) in downloaded)
            {
                string path = ResolvePath(package, component);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, bytes, cancellation);
            }
            ValidatePackage(package, catalog);
            progress?.Report("LumeniteFX downloaded and verified.");
            return package;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
        {
            cancellation.ThrowIfCancellationRequested();
            throw new IOException("LumeniteFX could not be downloaded or verified. Connect to the internet and review again; no game files were modified. " + ex.Message, ex);
        }
        finally { gate.Release(); }
    }
}
