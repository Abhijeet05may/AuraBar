using System.Drawing;
using System.Drawing.Imaging;
using Microsoft.UI.Xaml.Media;

namespace AuraBar.App.Shell;

/// <summary>The icon of an executable, as shown in Explorer, for the System tab's app rows.</summary>
internal static class AppIcons
{
    // Rows show icons at 30 epx; decoded at twice that so they stay sharp at 200% scaling.
    private const int Pixels = 60;

    /// <summary>
    /// Extracts the icon of <paramref name="executablePath"/> on a background thread and decodes
    /// it on the calling (UI) thread. Returns <c>null</c> when the file has no readable icon.
    /// </summary>
    public static async Task<ImageSource?> LoadAsync(string executablePath)
    {
        var png = await Task.Run(() =>
        {
            try
            {
                using var icon = Icon.ExtractAssociatedIcon(executablePath);
                if (icon is null)
                    return null;
                using var bitmap = icon.ToBitmap();
                using var stream = new MemoryStream();
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                return null;
            }
        });

        return await ArtDecoder.DecodeAsync(png, Pixels);
    }
}
