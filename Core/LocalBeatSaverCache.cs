using System.Reflection;

namespace BiliSaber.Core;

internal static class LocalBeatSaverCache
{
    private const int CacheAgeLimitHours = 24 * 365 * 20;
    private static readonly string CachePath = Path.Combine(Environment.CurrentDirectory, "UserData", "SongDetailsCache.proto");
    private static readonly Lazy<Task<Func<string, string?>?>> Lookup = new(LoadAsync);

    internal static async Task<string?> FindAsync(string hash, CancellationToken ct)
    {
        if (!File.Exists(CachePath)) return null;
        try
        {
            var load = Lookup.Value;
            if (!load.IsCompleted &&
                await Task.WhenAny(load, Task.Delay(TimeSpan.FromSeconds(2), ct)).ConfigureAwait(false) != load)
            {
                ct.ThrowIfCancellationRequested();
                return null;
            }
            ct.ThrowIfCancellationRequested();
            var find = await load.ConfigureAwait(false);
            return find?.Invoke(hash);
        }
        catch (Exception ex) when (ex is TargetInvocationException or TypeInitializationException or
            TypeLoadException or IOException or InvalidOperationException or MissingMemberException)
        {
            // An unavailable or incompatible optional cache falls back to BeatSaver.
            return null;
        }
    }

    private static async Task<Func<string, string?>?> LoadAsync()
    {
        var details = Type.GetType("SongDetailsCache.SongDetails, SongDetailsCache", throwOnError: false);
        if (details?.GetMethod("Init", new[] { typeof(int) })?.Invoke(null, new object[] { CacheAgeLimitHours }) is not Task load)
            return null;

        // Use the public cache API. The age allowance lets the installed library reuse its disk copy.
        await load.ConfigureAwait(false);
        var instance = load.GetType().GetProperty("Result")?.GetValue(load);
        var songs = details.GetField("songs")?.GetValue(instance);
        var findByHash = songs?.GetType().GetMethod("FindByHash");
        var key = details.Assembly.GetType("SongDetailsCache.Structs.Song")?.GetProperty("key");
        if (songs == null || findByHash == null || key == null) return null;

        return hash =>
        {
            var args = new object?[] { hash, null };
            return findByHash.Invoke(songs, args) is true ? key.GetValue(args[1]) as string : null;
        };
    }
}
