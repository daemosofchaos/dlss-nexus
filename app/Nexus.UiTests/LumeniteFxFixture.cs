using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using Nexus.Core;

internal static partial class Program
{
    private static LumeniteFxService? fixtureLumeniteService;
    private static LumeniteFxPackage? fixtureLumenitePackage;
    private static LumeniteFixtureHandler? fixtureLumeniteHandler;

    private static void PrepareLumeniteFixture(string output, BundleCatalog catalog)
    {
        if (LumeniteFxService.ValidateCatalog(catalog).Count == 0) return;
        string archivePath = Environment.GetEnvironmentVariable("NEXUS_LUMENITE_FIXTURE_ZIP")
            ?? throw new InvalidOperationException("Set NEXUS_LUMENITE_FIXTURE_ZIP to the pinned upstream LumeniteFX archive for embedded integration tests.");
        using var zip = ZipFile.OpenRead(archivePath);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var component in LumeniteFxService.ValidateCatalog(catalog))
        {
            string path = component.PayloadPath["reshade-shaders/".Length..];
            var entry = zip.Entries.Single(e => e.FullName.EndsWith("/" + path, StringComparison.Ordinal));
            using var input = entry.Open(); using var outputFile = new MemoryStream(); input.CopyTo(outputFile);
            files.Add(path, outputFile.ToArray());
        }
        fixtureLumeniteHandler = new LumeniteFixtureHandler(files);
        fixtureLumeniteService = new LumeniteFxService(Path.Combine(output, "lumenite-cache"), new HttpClient(fixtureLumeniteHandler));
    }

    private static InstallOptions WithFixtureLumenite(InstallOptions options) => options with { LumeniteFx = fixtureLumenitePackage };

    private sealed class LumeniteFixtureHandler(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests++;
            string prefix = "/" + LumeniteFxService.Revision + "/";
            string path = request.RequestUri!.AbsolutePath;
            int offset = path.IndexOf(prefix, StringComparison.Ordinal);
            if (request.RequestUri.Host != "raw.githubusercontent.com" || offset < 0 || !files.TryGetValue(path[(offset + prefix.Length)..], out var bytes))
                throw new HttpRequestException("Unexpected fixture download.");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new ByteArrayContent(bytes) });
        }
    }
}
