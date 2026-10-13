using System.Globalization;
using System.Text.Json;

namespace AuraBar.Core.Services;

/// <summary>A photo offered as a wallpaper, from the online gallery.</summary>
/// <param name="Id">The gallery's id of the photo.</param>
/// <param name="Author">Who took it (shown as credit).</param>
/// <param name="Width">Full width in pixels.</param>
/// <param name="Height">Full height in pixels.</param>
public sealed record OnlineWallpaper(string Id, string Author, int Width, int Height)
{
    /// <summary>The photo cropped to <paramref name="width"/> × <paramref name="height"/> pixels.</summary>
    public string Url(int width, int height) =>
        string.Create(CultureInfo.InvariantCulture, $"{OnlineWallpaperService.BaseUrl}id/{Uri.EscapeDataString(Id)}/{width}/{height}.jpg");
}

/// <summary>
/// Wallpapers from the internet: photos from Unsplash, served by Lorem Picsum
/// (https://picsum.photos — no key, no account). Nothing is contacted until the user opens the
/// online gallery, and a picture is downloaded only when it is chosen.
/// </summary>
public sealed class OnlineWallpaperService(HttpClient http)
{
    /// <summary>Where the gallery lives.</summary>
    public const string BaseUrl = "https://picsum.photos/";

    /// <summary>How many downloaded wallpapers are kept on disk; older ones are deleted.</summary>
    public const int KeepFiles = 12;

    // Smaller or upright photos make poor wallpapers.
    private const int MinWidth = 1600;

    /// <summary>Folder the chosen pictures are saved in (Windows needs a file to show).</summary>
    public static string Folder { get; } = Path.Combine(AppPaths.DataDirectory, "wallpapers");

    /// <summary>One page of the gallery: landscape photos large enough for a screen.</summary>
    /// <exception cref="HttpRequestException">The gallery could not be reached.</exception>
    public async Task<IReadOnlyList<OnlineWallpaper>> ListAsync(int page, int count, CancellationToken cancellationToken = default)
    {
        var url = string.Create(CultureInfo.InvariantCulture, $"{BaseUrl}v2/list?page={Math.Max(1, page)}&limit={Math.Clamp(count, 1, 100)}");
        using var response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return Parse(json);
    }

    /// <summary>
    /// Downloads <paramref name="photo"/> at the screen's size and returns the file's path. A
    /// picture downloaded before is reused.
    /// </summary>
    /// <exception cref="HttpRequestException">The picture could not be downloaded.</exception>
    /// <exception cref="IOException">It could not be saved.</exception>
    public async Task<string> DownloadAsync(OnlineWallpaper photo, int width, int height, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Folder);
        var name = string.Create(CultureInfo.InvariantCulture, $"picsum-{Safe(photo.Id)}-{width}x{height}.jpg");
        var path = Path.Combine(Folder, name);
        if (File.Exists(path) && new FileInfo(path).Length > 0)
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow); // the one in use is the last to be pruned
            return path;
        }

        // To a temporary name first, so a download that breaks off never leaves half a picture.
        var partial = path + ".part";
        using (var response = await http.GetAsync(photo.Url(width, height), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None);
            await using (file.ConfigureAwait(false))
                await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
        }

        File.Move(partial, path, overwrite: true);
        Prune(path);
        return path;
    }

    /// <summary>Reads the gallery's list (<c>[{ "id", "author", "width", "height", … }]</c>).</summary>
    public static IReadOnlyList<OnlineWallpaper> Parse(ReadOnlySpan<byte> json)
    {
        var photos = new List<OnlineWallpaper>();
        var reader = new Utf8JsonReader(json);
        try
        {
            using var document = JsonDocument.ParseValue(ref reader);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return photos;

            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
                    || !item.TryGetProperty("width", out var width) || !width.TryGetInt32(out var w)
                    || !item.TryGetProperty("height", out var height) || !height.TryGetInt32(out var h))
                {
                    continue;
                }

                if (w < MinWidth || w <= h || id.GetString() is not { Length: > 0 } text)
                    continue;
                var author = item.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : "";
                photos.Add(new OnlineWallpaper(text, author, w, h));
            }
        }
        catch (JsonException)
        {
            // Not the list we expected: nothing to offer.
        }

        return photos;
    }

    /// <summary>Deletes the oldest downloads beyond <see cref="KeepFiles"/>, never <paramref name="keep"/>.</summary>
    private static void Prune(string keep)
    {
        try
        {
            var old = new DirectoryInfo(Folder).GetFiles("picsum-*.jpg")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(KeepFiles)
                .Where(f => !string.Equals(f.FullName, keep, StringComparison.OrdinalIgnoreCase));
            foreach (var file in old)
                file.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file still in use as a wallpaper elsewhere: it goes next time.
        }
    }

    private static string Safe(string id) => string.Concat(id.Where(char.IsAsciiLetterOrDigit));
}
