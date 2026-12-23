using System.Text.Json.Nodes;
using HighSaber.Server.Maps;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HighSaber.Tests;

public sealed class BatchTests
{
    sealed class FakeBatches(params BatchMap[] maps) : IBatchSource
    {
        public Task<List<BatchMap>> GetAsync(int first, int last, CancellationToken cancel) => Task.FromResult(maps.Where(m => m.Batch >= first && m.Batch <= last).ToList());
        public Task<List<BatchMap>> GetLinkedAsync(string link, CancellationToken cancel) => Task.FromResult(link == "gone" ? [] : new List<BatchMap> { Map(BeatLeaderBatches.Linked, Fixtures.Hash) });
        public Task<List<BatchMap>> GetVivifyAsync(int upvotes, CancellationToken cancel) => Task.FromResult(new List<BatchMap> { Map(BeatLeaderBatches.Vivify, Fixtures.Hash), maps[0] });
        public Task<List<BatchMap>> GetMapAsync(string hash, CancellationToken cancel) => Task.FromResult(new List<BatchMap>());
    }

    static BatchMap Map(int batch, string hash) => new(batch, new(hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), "Standard", "Expert");

    [Theory]
    [InlineData(0, null)]
    [InlineData(1762509600, 169)]
    [InlineData(1762509599, 168)]
    [InlineData(1762509600 - 168L * 604800, 1)] // Friday 19 August 2022, 10:00 UTC
    [InlineData(1689329400, 48)] // 14 July 2023, 10:10 UTC
    public void Batches_are_numbered_like_on_BeatLeader(long rankedTime, int? batch) => Assert.Equal(batch, BeatLeaderBatches.BatchOf(rankedTime));

    [Theory]
    [InlineData("1-48", 1, 48)]
    [InlineData("12", 12, 12)]
    [InlineData("All", 0, int.MaxValue)]
    public void Reads_a_range(string text, int first, int last) => Assert.Equal((first, last), BatchService.Parse(text));

    [Theory]
    [InlineData("5-2")]
    [InlineData("0-3")]
    [InlineData("a")]
    [InlineData("1-2-3")]
    public void Refuses_a_wrong_range(string text) => Assert.Null(BatchService.Parse(text));

    [Fact]
    public void Counts_maps_of_no_batch_as_before_them_and_leaves_out_unknown_difficulties()
    {
        string Entry(long time, string name) => new JsonObject { ["song"] = new JsonObject { ["hash"] = Fixtures.Hash.ToUpperInvariant() }, ["difficulty"] = new JsonObject { ["rankedTime"] = time, ["modeName"] = "Standard", ["difficultyName"] = name } }.ToJsonString();
        var read = BeatLeaderBatches.Read(new[] { Entry(0, "Expert"), Entry(1762509600, "Expert"), Entry(1762509600, "Lawless") }.Select(t => JsonNode.Parse(t)!)).ToList();
        Assert.Equal([(0, Fixtures.Hash), (169, Fixtures.Hash)], read.Select(m => (m.Batch, m.Song.Hash)));
    }

    [Theory]
    [InlineData("https://beatleader.com/leaderboard/global/4da50x71/42", "https://api.beatleader.com/leaderboard/4da50x71?count=0")]
    [InlineData("https://beatsaver.com/maps/5575d", "https://api.beatsaver.com/maps/id/5575d")]
    [InlineData("https://beatsaver.com.evil.example/maps/5575d", null)]
    [InlineData("http://127.0.0.1/maps/1", null)]
    public void Knows_two_kinds_of_links(string link, string? address) => Assert.Equal(address, BeatLeaderBatches.AddressOf(link));

    [Fact]
    public void Reads_all_difficulties_of_a_BeatSaver_map()
    {
        var read = BeatLeaderBatches.ReadLinked(JsonNode.Parse("""
            {"id":"5575d","metadata":{"songName":"Animal","songAuthorName":"Three","levelAuthorName":"M","bpm":120,"duration":60},"versions":[{"state":"Published","hash":"9203CA23075927E8C9D9E07369DD39CD6B9EFEE1","coverURL":"c",
              "diffs":[{"characteristic":"Standard","difficulty":"ExpertPlus"},{"characteristic":"Legacy","difficulty":"ExpertPlus"}]}]}
            """));
        Assert.Equal(["Standard", "Legacy"], read.Select(m => m.Mode));
        Assert.Equal(("9203ca23075927e8c9d9e07369dd39cd6b9efee1", "5575d", "Animal"), (read[0].Song.Hash, read[0].Song.Key, read[0].Song.Name));
        Assert.Empty(BeatLeaderBatches.ReadLinked(JsonNode.Parse("""{"id":"1","metadata":{},"versions":[{"state":"Published","hash":"9203ca23075927e8c9d9e07369dd39cd6b9efee1","diffs":[{"characteristic":"Standard","difficulty":"Easy"}]}]}"""), Fixtures.Hash));
    }

    [Fact]
    public void Takes_liked_Vivify_maps_that_people_made()
    {
        string Entry(int upvotes, string more) => $$"""{"id":"1","metadata":{},"stats":{"upvotes":{{upvotes}}},{{more}}"versions":[{"state":"Published","hash":"{{upvotes:x40}}","diffs":[{"characteristic":"Standard","difficulty":"Easy"},{"characteristic":"Lawless","difficulty":"Expert"}]}]}""";
        var read = BeatLeaderBatches.ReadVivify(new[] { Entry(35, ""), Entry(36, "\"automapper\":false,\"declaredAi\":\"None\","), Entry(50, "\"automapper\":true,"), Entry(51, "\"declaredAi\":\"SageScore\","), Entry(52, "") }.Select(t => JsonNode.Parse(t)!), 35).ToList();
        Assert.Equal([36, 36, 52, 52], read.Select(m => Convert.ToInt32(m.Song.Hash, 16)));
        Assert.All(read, m => Assert.Equal(BeatLeaderBatches.Vivify, m.Batch));
    }

    [Fact]
    public async Task Rates_Vivify_maps_last()
    {
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(new FakeBatches(Map(1, Fixtures.Unpublished)))) };
        app.Settings["Batches:Range"] = "1-2";
        app.Settings["Batches:PauseSeconds"] = "0";
        app.Settings["Batches:VivifyAbove"] = "35";
        using var browser = app.CreateClient();
        JsonNode? home = null;
        for (int i = 0; i < 200 && (string?)home?["batches"]?["state"] != "done"; i++, await Task.Delay(50)) home = await App.Json(await browser.GetAsync("/api/home"));
        Assert.Equal(("done", 2, 1), ((string?)home!["batches"]!["state"], (int)home["batches"]!["done"]!, (int)home["counts"]!["maps"]!));
    }

    [Fact]
    public async Task Rates_links_after_the_range()
    {
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(new FakeBatches(Map(1, Fixtures.Unpublished)))) };
        app.Settings["Batches:Range"] = "all";
        app.Settings["Batches:Links"] = "gone, https://example.com/a";
        app.Settings["Batches:PauseSeconds"] = "0";
        using var browser = app.CreateClient();
        JsonNode? home = null;
        for (int i = 0; i < 200 && (string?)home?["batches"]?["state"] != "done"; i++, await Task.Delay(50)) home = await App.Json(await browser.GetAsync("/api/home"));
        Assert.Equal(("done", 1, 2, 1), ((string?)home!["batches"]!["state"], (int)home["batches"]!["last"]!, (int)home["batches"]!["done"]!, (int)home["counts"]!["maps"]!));
    }

    [Fact]
    public async Task Rates_everything_with_all()
    {
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(new FakeBatches(Map(0, Fixtures.Hash), Map(226, Fixtures.Unpublished)))) };
        app.Settings["Batches:Range"] = "all";
        app.Settings["Batches:PauseSeconds"] = "0";
        using var browser = app.CreateClient();
        JsonNode? state = null;
        for (int i = 0; i < 200 && (string?)state?["state"] != "done"; i++, await Task.Delay(50)) state = (await App.Json(await browser.GetAsync("/api/home")))["batches"];
        Assert.Equal(("done", 0, 226, 2), ((string?)state!["state"], (int)state["first"]!, (int)state["last"]!, (int)state["done"]!));
    }

    [Fact]
    public async Task Rates_the_chosen_batches_and_lists_them_before_anyone_plays()
    {
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(new FakeBatches(Map(1, Fixtures.Hash), Map(2, Fixtures.Unpublished), Map(3, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")))) };
        app.Settings["Batches:Range"] = "1-2";
        app.Settings["Batches:PauseSeconds"] = "0";
        using var browser = app.CreateClient();
        JsonNode home = null!;
        for (int i = 0; i < 200; i++)
        {
            home = await App.Json(await browser.GetAsync("/api/home"));
            if ((string?)home["batches"]?["state"] == "done") break;
            await Task.Delay(50);
        }
        Assert.Equal("done", (string?)home["batches"]!["state"]);
        Assert.Equal(2, (int)home["batches"]!["done"]!);
        Assert.Equal(1, (int)home["counts"]!["maps"]!);
        async Task<int> Total(string query) => (int)(await App.Json(await browser.GetAsync("/api/maps" + query)))["total"]!;
        Assert.Equal(1, await Total(""));
        Assert.Equal(0, await Total("?played=true"));
        Assert.Equal(1, await Total("?difficulty=Expert&from=0&to=20"));
        Assert.Equal(0, await Total("?from=20"));
        Assert.Equal(0, await Total("?difficulty=Easy"));
        var board = await App.Json(await browser.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert"));
        Assert.Single(board["others"]!.AsArray());
        Assert.Empty(board["scores"]!.AsArray());
        Assert.Matches($"^{Fixtures.Hash} Expert [0-9]+\\.[0-9]{{2}} Standard\n$", await browser.GetStringAsync("/api/ranked"));
    }
}
