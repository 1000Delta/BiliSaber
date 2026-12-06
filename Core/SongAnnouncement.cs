using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BiliSaber.Core;

public static class SongAnnouncement
{
    private static readonly HttpClient BeatSaver = new()
    {
        Timeout = TimeSpan.FromSeconds(3),
        MaxResponseContentBufferSize = 256 * 1024
    };
    private static readonly Regex HashPattern = new(@"\Acustom_level_([0-9a-f]{40})(?:\s+WIP)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex KeyPattern = new(@"\A[0-9a-fA-F]{1,8}\z");

    static SongAnnouncement()
    {
        BeatSaver.DefaultRequestHeaders.UserAgent.ParseAdd("BiliSaber");
    }

    public static string? GetHash(string levelId)
    {
        var match = HashPattern.Match(levelId);
        return match.Success ? match.Groups[1].Value : null;
    }

    public static async Task<string> CreateAsync(string songName, string levelId, CancellationToken ct)
    {
        string? key = null;
        if (GetHash(levelId) is string hash)
        {
            key = await LocalBeatSaverCache.FindAsync(hash, ct).ConfigureAwait(false);
            if (key != null && KeyPattern.IsMatch(key)) return Format(songName, key);

            try
            {
                using var response = await BeatSaver.GetAsync("https://api.beatsaver.com/maps/hash/" + hash, ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var map = JObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    key = (string?)map["id"];
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or JsonException or IOException or ArgumentException)
            {
                // A missing or unavailable BeatSaver entry still has a local song title.
            }
        }
        ct.ThrowIfCancellationRequested();
        return Format(songName, key);
    }

    public static string Format(string songName, string? key)
    {
        string title = Regex.Replace(songName.Trim(), @"\s+", " ");
        if (title.Length == 0) return "";
        // Budget for a standard Bilibili live message and always retain the map key.
        string prefix = key != null && KeyPattern.IsMatch(key) ? "[!bsr " + key.ToLowerInvariant() + "] " : "";
        int titleLimit = 20 - prefix.Length;
        if (title.Length > titleLimit)
        {
            var characters = StringInfo.GetTextElementEnumerator(title);
            int end = 0;
            while (characters.MoveNext())
            {
                int next = characters.ElementIndex + characters.GetTextElement().Length;
                if (next >= titleLimit) break;
                end = next;
            }
            title = title.Substring(0, end).TrimEnd() + "…";
        }
        return prefix + title;
    }
}
