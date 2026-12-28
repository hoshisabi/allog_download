using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Adventure_League_Log_Downloader.Services;

namespace Adventure_League_Log_Downloader.Tests;

/// <summary>
/// In-memory stand-in for adventurersleaguelog.com. Page 1 of the character list shows <see cref="Characters"/>; later
/// pages are empty, so the scraper's extra-page probing stops. <c>/users/42/characters/{id}.csv</c> serves the standard
/// CSV fixture unless <see cref="CsvStatus"/> says otherwise.
/// </summary>
internal sealed class FakeSite : HttpMessageHandler
{
    public const string UserId = "42";

    public List<(string Id, string Name)> Characters { get; } = [];
    public Dictionary<string, HttpStatusCode> CsvStatus { get; } = [];
    public List<string> CsvRequests { get; } = [];

    /// <summary>Overrides the response for a character id's CSV, for failures other than a status code.</summary>
    public Dictionary<string, Func<HttpContent>> CsvContent { get; } = [];

    /// <summary>Overrides whole responses, keyed by path and query (for example <c>/users/42/characters?page=2</c>).</summary>
    public Dictionary<string, Func<HttpResponseMessage>> Pages { get; } = [];

    /// <summary>DM session id → magic items HTML for its page (empty for none; see <see cref="ItemsTable"/>).</summary>
    public Dictionary<string, string> DmSessions { get; } = [];
    public List<string> DmDetailRequests { get; } = [];

    /// <summary>A signed-in session on this site.</summary>
    public IAdventurersLeagueAuth Auth() => new FakeAuth(this);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var path = request.RequestUri!.AbsolutePath;
        var query = request.RequestUri.Query;

        if (Pages.TryGetValue(path + query, out var page))
            return Task.FromResult(page());

        if (path == $"/users/{UserId}/characters")
            return Task.FromResult(Html(query == "?page=1" ? CharacterPage() : "<html><body><table><tbody></tbody></table></body></html>"));

        var csvPrefix = $"/users/{UserId}/characters/";
        if (path.StartsWith(csvPrefix, StringComparison.Ordinal) && path.EndsWith(".csv", StringComparison.Ordinal))
        {
            var id = path[csvPrefix.Length..^".csv".Length];
            CsvRequests.Add(id);
            if (CsvStatus.TryGetValue(id, out var status))
                return Task.FromResult(new HttpResponseMessage(status));
            if (CsvContent.TryGetValue(id, out var content))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content() });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(CsvTestFixtures.StandardCharacterCsv, Encoding.UTF8, "text/csv")
            });
        }

        var dmPath = $"/users/{UserId}/dm_log_entries";
        if (path == dmPath)
            return Task.FromResult(Html(DmListPage()));
        if (path.StartsWith(dmPath + "/", StringComparison.Ordinal))
        {
            var id = path[(dmPath.Length + 1)..];
            DmDetailRequests.Add(id);
            return Task.FromResult(Html(DmDetailPage(DmSessions[id])));
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private string DmListPage()
    {
        var rows = string.Concat(DmSessions.Keys.Select(id =>
            $"<tr><td>2024-01-02</td><td>DDAL00-01</td><td>1</td><td></td><td></td><td></td><td><a title=\"Show Log Entry\" href=\"/users/{UserId}/dm_log_entries/{id}\">Show</a></td></tr>"));
        return $"<html><body><div class=\"season9_format\"><table><tbody id=\"menu_items\">{rows}</tbody></table></div></body></html>";
    }

    private static string DmDetailPage(string items) =>
        "<html><body>" +
        "<div class=\"form-group col-md-4\"><strong>Adventure Title</strong> <br> DDAL00-01</div>" +
        "<div class=\"form-group col-md-2\"><strong>GP +/-</strong> <br> 50</div>" +
        items + "</body></html>";

    /// <summary>Same shape as the site's <c>magic_items/_list.erb</c>: header and item rows directly in the table.</summary>
    public static string ItemsTable(params string[] rows) =>
        "<table><tr><th>Character</th><th>Name</th><th>Rarity</th><th>Location</th><th>Table</th><th>Result</th><th>Counts?</th></tr>" +
        string.Concat(rows) + "</table>";

    public static string ItemRow(params string[] cells) => $"<tr>{string.Concat(cells.Select(c => $"<td>{c}</td>"))}</tr>";

    public static string ItemNotesRow(string notes) => $"<tr><td colspan=\"6\">{notes}</td></tr>";

    public string CharacterPage(int lastPage = 1)
    {
        var rows = string.Concat(Characters.Select(c =>
            $"<tr><td>S10</td><td><a href=\"/characters/{c.Id}\">{c.Name}</a></td><td>Elf</td><td>Wizard</td><td>5</td><td></td></tr>"));
        return $"<html><body><table><tbody>{rows}</tbody></table><a href=\"?page={lastPage}\">Last</a></body></html>";
    }

    public static HttpResponseMessage Html(string html) =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private sealed class FakeAuth(FakeSite site) : IAdventurersLeagueAuth
    {
        private readonly HttpClient _client = new(site) { BaseAddress = new Uri("https://www.adventurersleaguelog.com") };

        public Task<HttpClient> GetAuthenticatedClientAsync() => Task.FromResult(_client);

        public Task<string> GetUserIdAsync() => Task.FromResult(UserId);
    }
}
