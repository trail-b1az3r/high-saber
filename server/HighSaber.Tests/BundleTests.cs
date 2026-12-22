using System.IO.Compression;
using System.Net;
using HighSaber.Server.Viewer;
using Microsoft.Extensions.Logging.Abstractions;

namespace HighSaber.Tests;

public sealed class BundleTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("bundle").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    sealed class Repository(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            lock (Asked) Asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(answer(request.RequestUri!.ToString()));
        }
    }

    static HttpResponseMessage Text(string text) => new() { Content = new StringContent(text) };
    static HttpResponseMessage Nothing => new(HttpStatusCode.NotFound);
    static BundleSource Source(Repository repository) => new(new(repository), NullLogger<BundleSource>.Instance);

    void Info(string bundles) => File.WriteAllText(Path.Combine(folder, "Info.dat"), $$$"""{"_customData":{"_assetBundle":{{{bundles}}}}}""");
    List<string> Packed()
    {
        using var zip = new ZipArchive(MapPackage.Pack(folder));
        return [.. zip.Entries.Select(e => e.FullName)];
    }

    [Fact]
    public async Task A_missing_bundle_comes_from_the_repository_once()
    {
        Info("""{"_windows2019":1,"_windows2021":22,"_android2021":333}""");
        var repository = new Repository(url => url.EndsWith("/333") ? Nothing : url.EndsWith("/22") ? Text("""{"status":"approved","downloadUrl":"https://elsewhere.example/x"}""") : url == "https://cdn.repo.totalbs.dev/22.vivify" ? Text("UnityFS...") : throw new InvalidOperationException(url));
        var source = Source(repository);
        Assert.All(await Task.WhenAll(source.AddAsync(folder, default), source.AddAsync(folder, default)), Assert.True);
        Assert.True(await source.AddAsync(folder, default));
        // The one for Quest first. Only ever from the repository itself, whatever it says
        Assert.Equal(["https://repo.totalbs.dev/api/v1/bundles/333", "https://repo.totalbs.dev/api/v1/bundles/22", "https://cdn.repo.totalbs.dev/22.vivify"], repository.Asked);
        Assert.Equal(["Info.dat", "bundleWindows2021.vivify"], Packed());
        await File.WriteAllTextAsync(Path.Combine(folder, "bundleAndroid2021.vivify"), "UnityFS");
        Assert.Equal(["Info.dat", "bundleAndroid2021.vivify"], Packed());
    }

    [Fact]
    public async Task What_is_not_approved_or_not_a_bundle_stays_out()
    {
        Info("""{"_windows2021":22,"_windows2019":1}""");
        Assert.True(await Source(new(url => url.EndsWith("/22") ? Text("""{"status":"pending"}""") : url.EndsWith("/1") ? Text("""{"status":"approved"}""") : Text("<html>"))).AddAsync(folder, default));
        Assert.Equal(["Info.dat"], Directory.EnumerateFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_repository_that_is_away_is_asked_again()
    {
        Info("""{"_windows2021":22}""");
        Assert.False(await Source(new(_ => new(HttpStatusCode.BadGateway))).AddAsync(folder, default));
        Assert.True(await Source(new(url => url.EndsWith("/22") ? Text("""{"status":"approved"}""") : Text("UnityFS"))).AddAsync(folder, default));
        Assert.Contains("bundleWindows2021.vivify", Packed());
    }

    [Theory]
    [InlineData("\"text\"")]
    [InlineData("{\"_windows2021\":\"../../x\"}")]
    [InlineData("{\"_windows2021\":-5}")]
    public async Task Other_maps_ask_for_nothing(string bundles)
    {
        Info(bundles);
        Assert.True(await Source(new(url => throw new InvalidOperationException(url))).AddAsync(folder, default));
        await File.WriteAllTextAsync(Path.Combine(folder, "Info.dat"), "{ broken");
        Assert.True(await Source(new(url => throw new InvalidOperationException(url))).AddAsync(folder, default));
    }
}
