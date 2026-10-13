using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace AuraBar.Core.Interop;

/// <summary>
/// The shell's <c>IFileOperation</c>: copies and moves with Explorer's own progress, conflict and
/// error dialogs. Only the members AuraBar calls have real signatures; the rest are placeholders
/// that keep the vtable order.
/// </summary>
[GeneratedComInterface]
[Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
internal partial interface IFileOperation
{
    void Advise(nint sink, out uint cookie);

    void Unadvise(uint cookie);

    void SetOperationFlags(uint flags);

    void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);

    void SetProgressDialog(nint dialog);

    void SetProperties(nint properties);

    void SetOwnerWindow(nint hwndOwner);

    void ApplyPropertiesToItem(nint item);

    void ApplyPropertiesToItems(nint items);

    void RenameItem(nint item, [MarshalAs(UnmanagedType.LPWStr)] string newName, nint sink);

    void RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string newName);

    void MoveItem(nint item, nint destinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, nint sink);

    void MoveItems(nint items, nint destinationFolder);

    void CopyItem(nint item, nint destinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? copyName, nint sink);

    void CopyItems(nint items, nint destinationFolder);

    void DeleteItem(nint item, nint sink);

    void DeleteItems(nint items);

    void NewItem(nint destinationFolder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? templateName, nint sink);

    void PerformOperations();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool GetAnyOperationsAborted();
}

/// <summary>Copies or moves files and folders through the shell.</summary>
public static unsafe class FileOperationInterop
{
    /// <summary>Do not show progress.</summary>
    public const uint FOF_SILENT = 0x0004;

    /// <summary>Answer "yes to all" instead of asking.</summary>
    public const uint FOF_NOCONFIRMATION = 0x0010;

    /// <summary>Make moves and overwrites undoable (Ctrl+Z in Explorer).</summary>
    public const uint FOF_ALLOWUNDO = 0x0040;

    /// <summary>Create missing folders without asking.</summary>
    public const uint FOF_NOCONFIRMMKDIR = 0x0200;

    /// <summary>Do not show error dialogs.</summary>
    public const uint FOF_NOERRORUI = 0x0400;

    private const uint CLSCTX_ALL = 0x17;

    private static readonly Guid FileOperationClass = new("3ad05575-8857-4850-9277-11b85bdb8e09");
    private static readonly Guid ShellItemInterface = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    /// <summary>
    /// Copies (or moves) <paramref name="sources"/> into <paramref name="destinationFolder"/>.
    /// Blocks until the shell is done, so call it from a dedicated STA thread.
    /// </summary>
    /// <returns><c>false</c> when the user cancelled or skipped something.</returns>
    public static bool Transfer(IReadOnlyList<string> sources, string destinationFolder, bool move, uint flags)
    {
        Marshal.ThrowExceptionForHR(NativeMethods.CoCreateInstance(
            in FileOperationClass, 0, CLSCTX_ALL, typeof(IFileOperation).GUID, out var operationPointer));

        var items = new List<nint>(sources.Count + 1);
        IFileOperation? operation = null;
        try
        {
            operation = ComInterfaceMarshaller<IFileOperation>.ConvertToManaged((void*)operationPointer)!;
            operation.SetOperationFlags(flags);

            var destination = CreateItem(destinationFolder, items);
            foreach (var source in sources)
            {
                var item = CreateItem(source, items);
                if (move)
                    operation.MoveItem(item, destination, null, 0);
                else
                    operation.CopyItem(item, destination, null, 0);
            }

            operation.PerformOperations();
            return !operation.GetAnyOperationsAborted();
        }
        finally
        {
            foreach (var item in items)
                Marshal.Release(item);
            // Release the wrapper here, on the thread that created the object, not on the finalizer thread.
            ((object?)operation as ComObject)?.FinalRelease();
            Marshal.Release(operationPointer);
        }
    }

    private static nint CreateItem(string path, List<nint> owned)
    {
        Marshal.ThrowExceptionForHR(NativeMethods.SHCreateItemFromParsingName(path, 0, in ShellItemInterface, out var item));
        owned.Add(item);
        return item;
    }
}
