using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Interop;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace AuraBar.App.Shell;

/// <summary>
/// Records what is copied — only while the user has clipboard history switched on. Windows tells
/// us about each copy (an event; nothing polls), and nothing is recorded when the content is
/// marked private (password managers do that), comes from an app on the exclusion list, or comes
/// from AuraBar itself. It also does the reverse: putting an old entry back on the clipboard and
/// pasting it into the app the user was in.
/// </summary>
internal sealed class ClipboardWatcher(
    ISettingsService settings,
    ClipboardHistory history,
    PanelHost host,
    IAppLogger logger) : IDisposable
{
    // Larger copies are left alone: they are rarely something to paste again, and they would
    // make every later load of the history slow.
    private const int MaxTextLength = 200_000;
    private const long MaxImagePixels = 16_000_000;

    private static readonly string OwnName = Process.GetCurrentProcess().ProcessName;

    private nint _hwnd;
    private IDisposable? _listener;
    private bool _capturing;

    /// <summary>Raised (on the UI thread) after something was added to the history.</summary>
    public event EventHandler<ClipItem>? Captured;

    /// <summary>Whether copies are being recorded right now.</summary>
    public bool IsListening => _listener is not null;

    /// <summary>Connects to the window whose message loop receives the clipboard notifications.</summary>
    public void Attach(nint hwnd)
    {
        _hwnd = hwnd;
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        settings.Changed += (_, _) => dispatcher.TryEnqueue(Update);
        Update();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _listener?.Dispose();
        _listener = null;
    }

    /// <summary>Starts or stops listening to match the setting.</summary>
    private void Update()
    {
        var wanted = settings.Current.Clipboard.Enabled && _hwnd != 0;
        if (wanted == IsListening)
            return;

        if (wanted)
        {
            _listener = ClipboardInterop.Listen(_hwnd, OnCopied);
            logger.Info("Clipboard history: on.");
        }
        else
        {
            Dispose();
            logger.Info("Clipboard history: off.");
        }
    }

    private async void OnCopied()
    {
        if (_capturing)
            return; // one copy often raises several notifications
        _capturing = true;
        try
        {
            await CaptureAsync();
        }
        catch (Exception ex)
        {
            // The clipboard belongs to other apps and can fail in many ways. What it held is never logged.
            logger.Warn($"A copy could not be recorded ({ex.GetType().Name}).");
        }
        finally
        {
            _capturing = false;
        }
    }

    private async Task CaptureAsync()
    {
        var options = settings.Current.Clipboard;
        var source = ClipboardInterop.OwnerProcessName();
        if (source.Equals(OwnName, StringComparison.OrdinalIgnoreCase)
            || options.ExcludedApps.Any(app => app.Equals(source, StringComparison.OrdinalIgnoreCase))
            || ClipboardInterop.HasPrivacyFormat())
        {
            return;
        }

        var content = await ReadClipboardAsync();
        if (content is null || await IsExcludedFromHistoryAsync(content))
            return;

        ClipItem? item = null;
        byte[]? png = null;
        if (content.Contains(StandardDataFormats.StorageItems))
        {
            var paths = (await content.GetStorageItemsAsync()).Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (paths.Count > 0)
                item = new ClipItem { Kind = ClipKind.Files, Text = string.Join('\n', paths) };
        }
        else if (content.Contains(StandardDataFormats.Text))
        {
            var text = await content.GetTextAsync();
            if (!string.IsNullOrWhiteSpace(text) && text.Length <= MaxTextLength)
                item = new ClipItem { Kind = ClipMath.Classify(text, source), Text = text };
        }
        else if (content.Contains(StandardDataFormats.Bitmap))
        {
            var (bytes, width, height) = await ReadImageAsync(content);
            if (bytes is not null)
            {
                png = bytes;
                item = new ClipItem { Kind = ClipKind.Image, Width = width, Height = height };
            }
        }

        if (item is null)
            return;

        item = item with { CopiedAt = DateTimeOffset.Now, Source = source };
        history.Add(item, png, options.MaxItems, options.KeepDays);
        Captured?.Invoke(this, item);
    }

    /// <summary>The clipboard is shared; another app may hold it for a moment. One retry.</summary>
    private static async Task<DataPackageView?> ReadClipboardAsync()
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                return Clipboard.GetContent();
            }
            catch (Exception) when (attempt == 0)
            {
                await Task.Delay(120);
            }
            catch (Exception)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>"CanIncludeInClipboardHistory" with the value 0 means: keep this out of any history.</summary>
    private static async Task<bool> IsExcludedFromHistoryAsync(DataPackageView content)
    {
        if (!content.Contains(ClipboardInterop.CanIncludeInHistoryFormat))
            return false;

        try
        {
            if (await content.GetDataAsync(ClipboardInterop.CanIncludeInHistoryFormat) is IRandomAccessStream stream)
            {
                using (stream)
                {
                    var buffer = new Windows.Storage.Streams.Buffer(4);
                    var read = await stream.ReadAsync(buffer, 4, InputStreamOptions.None);
                    return read.Length < 4 || BitConverter.ToInt32(read.ToArray(), 0) == 0;
                }
            }
        }
        catch (Exception)
        {
            // Present but unreadable: err on the side of privacy.
        }

        return true;
    }

    private static async Task<(byte[]? Png, int Width, int Height)> ReadImageAsync(DataPackageView content)
    {
        var reference = await content.GetBitmapAsync();
        using var source = await reference.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(source);
        if ((long)decoder.PixelWidth * decoder.PixelHeight > MaxImagePixels)
            return (null, 0, 0);

        using var bitmap = await decoder.GetSoftwareBitmapAsync();
        using var target = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, target);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();

        var bytes = new byte[target.Size];
        target.Seek(0);
        await target.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return (bytes, (int)decoder.PixelWidth, (int)decoder.PixelHeight);
    }

    // ── Putting an entry back ───────────────────────────────────────────────

    /// <summary>Puts <paramref name="item"/> on the clipboard. Returns <c>false</c> if that failed.</summary>
    public async Task<bool> CopyAsync(ClipItem item)
    {
        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            switch (item.Kind)
            {
                case ClipKind.Image:
                    if (history.LoadImage(item.Id) is not { } png)
                        return false;
                    var stream = new InMemoryRandomAccessStream();
                    await stream.WriteAsync(png.AsBuffer());
                    stream.Seek(0);
                    package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
                    break;

                case ClipKind.Files:
                    var items = new List<IStorageItem>();
                    foreach (var path in item.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (File.Exists(path))
                            items.Add(await StorageFile.GetFileFromPathAsync(path));
                        else if (Directory.Exists(path))
                            items.Add(await StorageFolder.GetFolderFromPathAsync(path));
                    }

                    if (items.Count > 0)
                        package.SetStorageItems(items);
                    else
                        package.SetText(item.Text); // the files are gone: at least their paths
                    break;

                default:
                    package.SetText(item.Text);
                    break;
            }

            Clipboard.SetContent(package);
            Clipboard.Flush(); // so the content outlives this call (and AuraBar)
            return true;
        }
        catch (Exception ex)
        {
            logger.Warn($"An entry could not be put on the clipboard ({ex.GetType().Name}).");
            return false;
        }
    }

    /// <summary>
    /// Pastes <paramref name="item"/> where the user was working: puts it on the clipboard, closes
    /// the panel (which hands the keyboard back to that window) and then types Ctrl+V.
    /// </summary>
    public async Task PasteAsync(ClipItem item)
    {
        if (!await CopyAsync(item))
        {
            host.Toast(Loc.T("Could not put that on the clipboard"));
            return;
        }

        host.Hide();
        await Task.Delay(TimeSpan.FromMilliseconds(Tokens.Number("Clip.PasteDelayMs")));
        ClipboardInterop.SendPaste();
    }
}
