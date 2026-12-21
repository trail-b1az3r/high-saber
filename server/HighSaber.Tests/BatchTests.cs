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
    public void Reads_a_range(string text, int first, int last) => Assert.Equal((first, last), BatchService.Parse(text));

    [Theory]
    [InlineData("5-2")]
    [InlineData("0-3")]
    [InlineData("a")]
    [InlineData("1-2-3")]
    public void Refuses_a_wrong_range(string text) => Assert.Null(BatchService.Parse(text));

    [Fact]
    public void Leaves_out_maps_of_no_batch_or_without_a_known_difficulty()
    {
        string Entry(long time, string name) => new JsonObject { ["song"] = new JsonObject { ["hash"] = Fixtures.Hash.ToUpperInvariant() }, ["difficulty"] = new JsonObject { ["rankedTime"] = time, ["modeName"] = "Standard", ["difficultyName"] = name } }.ToJsonString();
        var read = BeatLeaderBatches.Read(new[] { Entry(0, "Expert"), Entry(1762509600, "Expert"), Entry(1762509600, "Lawless") }.Select(t => JsonNode.Parse(t)!)).ToList();
        var map = Assert.Single(read);
        Assert.Equal((169, Fixtures.Hash), (map.Batch, map.Song.Hash));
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
    }
}
