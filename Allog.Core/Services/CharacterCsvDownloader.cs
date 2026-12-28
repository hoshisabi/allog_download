using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Adventure_League_Log_Downloader.Services;

/// <summary>
/// Downloads per-character CSV exports from AdventurersLeagueLog.com (same URLs as the Python <c>csv_download</c> script).
/// </summary>
public sealed class CharacterCsvDownloader
{
    private readonly IAdventurersLeagueAuth _auth;

    public CharacterCsvDownloader(IAdventurersLeagueAuth auth)
    {
        _auth = auth;
    }

    /// <summary>
    /// Writes <c>character_{id}.csv</c> for each id into <paramref name="characterDataDirectory"/> (same folder as the characters JSON).
    /// </summary>
    /// <returns>Number of characters for which the HTTP request did not succeed.</returns>
    public async Task<int> DownloadAllAsync(
        IReadOnlyList<string> characterIdsOrdered,
        string characterDataDirectory,
        double delaySeconds,
        IProgress<CharacterScrapeReport>? progress,
        IReadOnlyList<CharacterRecord> charactersForUiSnapshot,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(characterIdsOrdered);

        var client = await _auth.GetAuthenticatedClientAsync();
        var userId = await _auth.GetUserIdAsync();

        Directory.CreateDirectory(characterDataDirectory);

        var total = characterIdsOrdered.Count;
        if (total == 0)
            return 0;

        var failed = 0;

        for (var i = 0; i < characterIdsOrdered.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var id = characterIdsOrdered[i];

            progress?.Report(new CharacterScrapeReport
            {
                Phase = CharacterScrapePhase.DownloadingCsvs,
                CharacterCount = charactersForUiSnapshot.Count,
                Characters = charactersForUiSnapshot,
                CsvIndex = i + 1,
                CsvCount = total,
                Detail = $"Downloading character CSVs: {i + 1} of {total}…"
            });

            var path = Path.Combine(characterDataDirectory, $"character_{id}.csv");
            var (ok, error) = await TryDownloadCsvToPathAsync(client, userId, id, path, ct);
            if (!ok)
            {
                failed++;
                progress?.Report(new CharacterScrapeReport
                {
                    Phase = CharacterScrapePhase.DownloadingCsvs,
                    CharacterCount = charactersForUiSnapshot.Count,
                    Characters = charactersForUiSnapshot,
                    CsvIndex = i + 1,
                    CsvCount = total,
                    Detail = $"CSV for character {id}: {error} (skipped)."
                });
            }

            if (delaySeconds > 0 && i < characterIdsOrdered.Count - 1)
            {
                var delayMs = (int)Math.Round(delaySeconds * 1000);
                await Task.Delay(delayMs, ct);
            }
        }

        return failed;
    }

    /// <summary>
    /// Downloads one character CSV into the standard filename under <paramref name="characterDataDirectory"/>.
    /// </summary>
    public async Task<bool> DownloadOneAsync(
        string characterId,
        string characterDataDirectory,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(characterId);

        var client = await _auth.GetAuthenticatedClientAsync();
        var userId = await _auth.GetUserIdAsync();
        Directory.CreateDirectory(characterDataDirectory);
        var path = Path.Combine(characterDataDirectory, $"character_{characterId}.csv");
        var (ok, _) = await TryDownloadCsvToPathAsync(client, userId, characterId, path, ct);
        return ok;
    }

    /// <summary>Writes the CSV response body to <paramref name="filePath"/>. An existing file is only replaced by a complete CSV.</summary>
    /// <returns><c>(true, "")</c> on success; otherwise <c>(false, reason)</c>.</returns>
    private static async Task<(bool Ok, string Error)> TryDownloadCsvToPathAsync(
        HttpClient client,
        string userId,
        string characterId,
        string filePath,
        CancellationToken ct)
    {
        var relativeUrl = $"/users/{userId}/characters/{Uri.EscapeDataString(characterId)}.csv";

        using var req = new HttpRequestMessage(HttpMethod.Get, relativeUrl);
        req.Headers.Accept.Clear();
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/csv"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
            return (false, $"HTTP {(int)resp.StatusCode}");

        // The site answers some refused requests by redirecting to a normal page, which arrives as 200 with HTML.
        if (string.Equals(resp.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
            return (false, "the site sent a web page instead of a CSV");

        await AtomicFile.WriteAsync(filePath, fs => resp.Content.CopyToAsync(fs, ct));
        return (true, string.Empty);
    }

    /// <summary>
    /// Folder that holds the characters JSON and per-character CSVs — the user’s chosen data directory.
    /// Same layout as Python <c>download_all_csv</c>: <c>character_{id}.csv</c> next to the JSON file (no extra subfolder).
    /// </summary>
    public static string GetCharacterDataDirectory(string charactersJsonPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(charactersJsonPath));
            if (!string.IsNullOrWhiteSpace(dir))
                return dir;
        }
        catch
        {
            // fall through
        }

        return Directory.GetCurrentDirectory();
    }
}
