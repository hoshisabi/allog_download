using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Adventure_League_Log_Downloader.Services;

namespace Adventure_League_Log_Downloader.Tests;

/// <summary>
/// Runs the DM session download against <see cref="FakeSite"/>, whose pages follow the structure of the site's own
/// templates (<c>dm_log_entries/show.erb</c> and <c>magic_items/_list.erb</c>).
/// </summary>
public class DmSessionScraperTests : IDisposable
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), $"allog_download_test_{Guid.NewGuid():N}");
    private readonly FakeSite _site = new();
    private readonly string _jsonPath;

    public DmSessionScraperTests()
    {
        Directory.CreateDirectory(_dataDir);
        _jsonPath = Path.Combine(_dataDir, "dm_sessions.json");
        _site.DmSessions["100"] = FakeSite.ItemsTable(
            FakeSite.ItemRow("", "Cloak of Protection", "Uncommon", "Chest", "F", "12", "true"),
            FakeSite.ItemNotesRow("Smells of &amp; brine"),
            FakeSite.ItemRow("Amy", "Potion of Healing", "Common", "", "", "", "false"));
        _site.DmSessions["200"] = "";
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataDir))
            Directory.Delete(_dataDir, recursive: true);
    }

    private Task<IReadOnlyDictionary<string, DmSessionRecord>> RunAsync() =>
        new DmSessionScraper(_site.Auth()).ScrapeAsync(_jsonPath, delaySeconds: 0, ct: TestContext.Current.CancellationToken);

    [Fact]
    public async Task ReadsMagicItemsFromTableWithoutTbody()
    {
        var sessions = await RunAsync();

        var items = sessions["100"].MagicItems!;
        Assert.Equal(["Cloak of Protection", "Potion of Healing"], items.Select(i => i.Name));

        var cloak = items[0];
        Assert.Equal(("Uncommon", "Chest", "F", "12"), (cloak.Rarity, cloak.LocationFound, cloak.Table, cloak.TableResult));
        Assert.Null(cloak.Character);
        Assert.True(cloak.CountsTowardLimit);
        Assert.Equal("Smells of & brine", cloak.Notes);

        Assert.Equal("Amy", items[1].Character);
        Assert.False(items[1].CountsTowardLimit);
        Assert.Null(items[1].Notes);
    }

    [Fact]
    public async Task SessionWithoutItems_HasNullItemsAndIsNotFetchedAgain()
    {
        var sessions = await RunAsync();
        Assert.Null(sessions["200"].MagicItems);

        _site.DmDetailRequests.Clear();
        await RunAsync();
        Assert.Empty(_site.DmDetailRequests);
    }

    [Fact]
    public async Task OnlyMissing_FetchesSessionsSavedWithAnEmptyItemListAgain()
    {
        await DmSessionJsonFile.SaveAsync(_jsonPath, new Dictionary<string, DmSessionRecord>
        {
            ["100"] = new() { Id = "100", DetailFetched = true, MagicItems = [] },
            ["200"] = new() { Id = "200", DetailFetched = true },
        }, TestContext.Current.CancellationToken);

        var sessions = await RunAsync();

        Assert.Equal(["100"], _site.DmDetailRequests);
        Assert.Equal(2, sessions["100"].MagicItems!.Count);
    }

    [Fact]
    public async Task ListPageHttpError_KeepsSavedSessions()
    {
        await RunAsync();
        var before = File.ReadAllText(_jsonPath);
        _site.Pages["/users/42/dm_log_entries?page=1"] = () => new HttpResponseMessage(HttpStatusCode.BadGateway);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(RunAsync);

        Assert.Contains("HTTP 502", ex.Message);
        Assert.Equal(before, File.ReadAllText(_jsonPath));
    }

    [Fact]
    public async Task DifferentPageInsteadOfSession_KeepsSavedDetailAndTriesAgainNextTime()
    {
        await DmSessionJsonFile.SaveAsync(_jsonPath, new Dictionary<string, DmSessionRecord>
        {
            ["100"] = new() { Id = "100", GpGained = "75", MagicItems = [], DetailFetched = true },
        }, TestContext.Current.CancellationToken);
        _site.Pages["/users/42/dm_log_entries/100"] = () => FakeSite.Html("<html><body>Sign in</body></html>");

        var sessions = await RunAsync();

        Assert.Equal("75", sessions["100"].GpGained);
        Assert.True(sessions["100"].NeedsDetail);
    }
}
