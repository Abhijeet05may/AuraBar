using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Json;
using AuraBar.Core.Models;

namespace AuraBar.Core.Services;

/// <summary>
/// Where the clipboard history lives on disk: an index (<c>clips.dat</c>) and one file per copied
/// image (<c>clips\{id}.dat</c>) under <c>%LOCALAPPDATA%\AuraBar</c>. Everything is encrypted with
/// Windows DPAPI for the current user — the files are useless to another account or on another PC,
/// and nothing that was copied is ever written to disk or to the log in readable form.
/// </summary>
public sealed class ClipboardStore(IAppLogger? logger = null, string? directory = null)
{
    // Binds the ciphertext to this purpose.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AuraBar.Clipboard.History.v1");

    private readonly string _index = Path.Combine(directory ?? AppPaths.DataDirectory, "clips.dat");
    private readonly string _images = Path.Combine(directory ?? AppPaths.DataDirectory, "clips");

    /// <summary>Reads the index. Empty when there is none or it cannot be decrypted.</summary>
    public List<ClipItem> Load()
    {
        try
        {
            if (!File.Exists(_index))
                return [];
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(_index), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize(plain, AppJsonContext.Default.ListClipItem) ?? [];
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
        {
            // Only the type of failure is logged — never content.
            logger?.Warn($"The clipboard history could not be read ({ex.GetType().Name}); starting empty.");
            return [];
        }
    }

    /// <summary>Writes the index (to a temporary file, then swapped in).</summary>
    public void Save(IReadOnlyList<ClipItem> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_index)!);
            var plain = JsonSerializer.SerializeToUtf8Bytes([.. items], AppJsonContext.Default.ListClipItem);
            var temp = _index + ".tmp";
            File.WriteAllBytes(temp, ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser));
            File.Move(temp, _index, overwrite: true);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            logger?.Error($"The clipboard history could not be saved ({ex.GetType().Name}).");
        }
    }

    /// <summary>Stores an image's PNG bytes for the item with <paramref name="id"/>.</summary>
    public bool SaveImage(string id, byte[] png)
    {
        try
        {
            Directory.CreateDirectory(_images);
            File.WriteAllBytes(ImagePath(id), ProtectedData.Protect(png, Entropy, DataProtectionScope.CurrentUser));
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            logger?.Error($"A copied image could not be saved ({ex.GetType().Name}).");
            return false;
        }
    }

    /// <summary>The PNG bytes of an item's image, or <c>null</c> when they are gone.</summary>
    public byte[]? LoadImage(string id)
    {
        try
        {
            var path = ImagePath(id);
            return File.Exists(path)
                ? ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser)
                : null;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Deletes an item's image file, if it has one.</summary>
    public void DeleteImage(string id)
    {
        try
        {
            File.Delete(ImagePath(id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind; "Clear all" removes the folder.
        }
    }

    /// <summary>Deletes the index and every image.</summary>
    public void Clear()
    {
        try
        {
            File.Delete(_index);
            if (Directory.Exists(_images))
                Directory.Delete(_images, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.Error($"The clipboard history could not be deleted ({ex.GetType().Name}).");
        }
    }

    // Ids are generated here (hex), but a hand-edited index must not be able to point outside the folder.
    private string ImagePath(string id) => Path.Combine(_images, Path.GetFileName(id) + ".dat");
}

/// <summary>
/// The clipboard history itself: the list, newest first, and every change to it. It is loaded from
/// disk the first time it is needed (the first copy after capture is switched on, or the first time
/// the tab opens) and saved after each change. Use from one thread (the UI thread).
/// </summary>
public sealed class ClipboardHistory(ClipboardStore store)
{
    private List<ClipItem>? _items;

    /// <summary>Raised after the list changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The entries, newest first.</summary>
    public IReadOnlyList<ClipItem> Items => Loaded;

    private List<ClipItem> Loaded => _items ??= store.Load();

    /// <summary>
    /// Records a new copy. For an image, <paramref name="png"/> is its PNG encoding. Entries that
    /// fall off the end (over <paramref name="maxItems"/>, or older than <paramref name="keepDays"/>)
    /// are deleted along with their image files.
    /// </summary>
    public void Add(ClipItem item, byte[]? png, int maxItems, int keepDays)
    {
        if (item.Kind == ClipKind.Image && (png is null || !store.SaveImage(item.Id, png)))
            return;

        var gone = ClipMath.Add(Loaded, item, maxItems).Concat(ClipMath.Expire(Loaded, DateTimeOffset.Now, keepDays));
        foreach (var dropped in gone.Where(d => d.Kind == ClipKind.Image))
            store.DeleteImage(dropped.Id);
        Commit();
    }

    /// <summary>Pins or unpins an entry.</summary>
    public void TogglePin(string id)
    {
        var index = Loaded.FindIndex(i => i.Id == id);
        if (index < 0)
            return;
        Loaded[index] = Loaded[index] with { Pinned = !Loaded[index].Pinned };
        Commit();
    }

    /// <summary>Deletes one entry (and its image).</summary>
    public void Remove(string id)
    {
        var index = Loaded.FindIndex(i => i.Id == id);
        if (index < 0)
            return;
        if (Loaded[index].Kind == ClipKind.Image)
            store.DeleteImage(id);
        Loaded.RemoveAt(index);
        Commit();
    }

    /// <summary>Deletes everything, pinned entries included.</summary>
    public void Clear()
    {
        _items = [];
        store.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The PNG bytes of an image entry, or <c>null</c>.</summary>
    public byte[]? LoadImage(string id) => store.LoadImage(id);

    /// <summary>Lets go of the list in memory; it is read from disk again when next needed.</summary>
    public void Unload() => _items = null;

    private void Commit()
    {
        store.Save(Loaded);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
