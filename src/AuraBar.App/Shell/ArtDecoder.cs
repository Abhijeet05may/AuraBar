using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace AuraBar.App.Shell;

/// <summary>Turns encoded cover art into a bitmap decoded at the size it will be shown at — never larger.</summary>
internal static class ArtDecoder
{
    /// <summary>
    /// Decodes <paramref name="bytes"/> to <paramref name="pixelWidth"/> pixels wide. Call on the
    /// UI thread. Returns <c>null</c> for missing or unreadable art.
    /// </summary>
    public static async Task<BitmapImage?> DecodeAsync(byte[]? bytes, int pixelWidth)
    {
        if (bytes is not { Length: > 0 })
            return null;

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);

            var image = new BitmapImage { DecodePixelWidth = pixelWidth };
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception)
        {
            return null; // not an image this PC can decode
        }
    }
}
