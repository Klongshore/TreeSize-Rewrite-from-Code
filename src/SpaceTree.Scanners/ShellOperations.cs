using System.IO;
using System.Runtime.InteropServices;
using SpaceTree.Core;

namespace SpaceTree.Scanners;

/// <summary>
/// Recycles and permanently deletes with the Windows <c>IFileOperation</c>. In <see cref="RecycleAsync"/>, an Item that
/// can't go to the Recycle Bin (too big, or a drive with none) is refused in <c>PreDeleteItem</c>, so it is never
/// deleted permanently by accident. Must run on the UI (STA) thread.
/// </summary>
public sealed class ShellOperations : IShellOperations
{
    private const uint FOF_SILENT = 0x0004;
    private const uint FOF_NOCONFIRMATION = 0x0010;
    private const uint FOF_ALLOWUNDO = 0x0040;
    private const uint FOF_NOERRORUI = 0x0400;
    private const uint FOFX_RECYCLEONDELETE = 0x00080000;
    private const uint TSF_DELETE_RECYCLE_IF_POSSIBLE = 0x80;
    private const uint SIGDN_FILESYSPATH = 0x80058000;

    /// <summary>HRESULT_FROM_WIN32(ERROR_CANCELLED): returned from PreDeleteItem to skip an Item.</summary>
    private const int ErrorCancelled = unchecked((int)0x800704C7);

    private const string RefusedMessage = "can't be moved to the Recycle Bin (too big, or this drive has no Recycle Bin)";

    private static readonly Guid FileOperationClsid = new("3ad05575-8857-4850-9277-11b85bdb8e09");
    private static readonly Guid ShellItemIid = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    public Task<IReadOnlyList<RecycleResult>> RecycleAsync(IReadOnlyList<string> paths) => Run(paths, permanent: false);

    /// <summary>Deletes with no Recycle Bin and no confirmation (the caller asked already). A junction or symbolic link goes, not its target.</summary>
    public Task<IReadOnlyList<RecycleResult>> DeletePermanentlyAsync(IReadOnlyList<string> paths) => Run(paths, permanent: true);

    private static Task<IReadOnlyList<RecycleResult>> Run(IReadOnlyList<string> paths, bool permanent)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var sink = new ProgressSink(permanent);
        var operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOperationClsid, throwOnError: true)!)!;
        try
        {
            operation.SetOperationFlags(permanent
                    ? FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT
                    : FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOFX_RECYCLEONDELETE);
            operation.Advise(sink, out var cookie);
            try
            {
                foreach (var path in paths)
                {
                    try
                    {
                        var iid = ShellItemIid;
                        SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item);
                        operation.DeleteItem(item, IntPtr.Zero);
                    }
                    catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
                    {
                        // Deleted in Explorer since the last scan (or not ours to open): report it and carry on.
                        sink.Results[path] = new RecycleResult(path, RecycleOutcome.Failed, FailureMessage(path, ex));
                    }
                }

                // Returns an "aborted" HRESULT when Items were skipped: not an error, the sink has every result.
                _ = operation.PerformOperations();
            }
            finally
            {
                operation.Unadvise(cookie);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(operation);
        }

        IReadOnlyList<RecycleResult> results = paths
            .Select(p => sink.Results.TryGetValue(p, out var r) ? r with { Path = p } : new RecycleResult(p, RecycleOutcome.Failed, "not processed"))
            .ToList();
        return Task.FromResult(results);
    }

    private static string FailureMessage(string path, Exception ex) =>
        ex is COMException { HResult: unchecked((int)0x80070002) or unchecked((int)0x80070003) } || !Path.Exists(path)
            ? "no longer exists"
            : ex.Message;

    private static string? PathOf(IShellItem item)
    {
        try
        {
            item.GetDisplayName(SIGDN_FILESYSPATH, out var name);
            try
            {
                return Marshal.PtrToStringUni(name);
            }
            finally
            {
                Marshal.FreeCoTaskMem(name);
            }
        }
        catch (COMException)
        {
            return null;
        }
    }

    [ComVisible(true)]
    private sealed class ProgressSink(bool permanent) : IFileOperationProgressSink
    {
        public Dictionary<string, RecycleResult> Results { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int PreDeleteItem(uint dwFlags, IShellItem psiItem)
        {
            if (permanent || (dwFlags & TSF_DELETE_RECYCLE_IF_POSSIBLE) != 0)
            {
                return 0;
            }

            if (PathOf(psiItem) is { } path)
            {
                Results[path] = new RecycleResult(path, RecycleOutcome.Refused, RefusedMessage);
            }

            return ErrorCancelled;
        }

        public int PostDeleteItem(uint dwFlags, IShellItem psiItem, int hrDelete, IShellItem? psiNewlyCreated)
        {
            if (PathOf(psiItem) is not { } path || (hrDelete == ErrorCancelled && Results.ContainsKey(path)))
            {
                return 0;
            }

            Results[path] = hrDelete >= 0
                ? new RecycleResult(path, permanent ? RecycleOutcome.Deleted : RecycleOutcome.Recycled, null)
                : new RecycleResult(path, RecycleOutcome.Failed, Marshal.GetExceptionForHR(hrDelete)?.Message ?? $"error 0x{hrDelete:X8}");
            return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int hrResult) => 0;
        public int PreRenameItem(uint dwFlags, IShellItem psiItem, string pszNewName) => 0;
        public int PostRenameItem(uint dwFlags, IShellItem psiItem, string pszNewName, int hrRename, IShellItem psiNewlyCreated) => 0;
        public int PreMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName) => 0;
        public int PostMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName, int hrMove, IShellItem psiNewlyCreated) => 0;
        public int PreCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName) => 0;
        public int PostCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName, int hrCopy, IShellItem psiNewlyCreated) => 0;
        public int PreNewItem(uint dwFlags, IShellItem psiDestinationFolder, string pszNewName) => 0;
        public int PostNewItem(uint dwFlags, IShellItem psiDestinationFolder, string pszNewName, string pszTemplateName, uint dwFileAttributes, int hrNew, IShellItem psiNewItem) => 0;
        public int UpdateProgress(uint iWorkTotal, uint iWorkSoFar) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

#pragma warning disable SYSLIB1054 // COM interface marshalling needs DllImport.
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);
#pragma warning restore SYSLIB1054

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, out IntPtr ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IFileOperationProgressSink pfops, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOperationFlags(uint dwOperationFlags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);
        void SetProgressDialog(IntPtr popd);
        void SetProperties(IntPtr pproparray);
        void SetOwnerWindow(IntPtr hwndOwner);
        void ApplyPropertiesToItem(IShellItem psiItem);
        void ApplyPropertiesToItems(IntPtr punkItems);
        void RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
        void RenameItems(IntPtr pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
        void MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
        void MoveItems(IntPtr punkItems, IShellItem psiDestinationFolder);
        void CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszCopyName, IntPtr pfopsItem);
        void CopyItems(IntPtr punkItems, IShellItem psiDestinationFolder);
        void DeleteItem(IShellItem psiItem, IntPtr pfopsItem);
        void DeleteItems(IntPtr punkItems);
        void NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName, [MarshalAs(UnmanagedType.LPWStr)] string pszTemplateName, IntPtr pfopsItem);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool pfAnyOperationsAborted);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hrResult);
        [PreserveSig] int PreRenameItem(uint dwFlags, IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
        [PreserveSig] int PostRenameItem(uint dwFlags, IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, int hrRename, IShellItem psiNewlyCreated);
        [PreserveSig] int PreMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
        [PreserveSig] int PostMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, int hrMove, IShellItem psiNewlyCreated);
        [PreserveSig] int PreCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
        [PreserveSig] int PostCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, int hrCopy, IShellItem psiNewlyCreated);
        [PreserveSig] int PreDeleteItem(uint dwFlags, IShellItem psiItem);
        [PreserveSig] int PostDeleteItem(uint dwFlags, IShellItem psiItem, int hrDelete, IShellItem? psiNewlyCreated);
        [PreserveSig] int PreNewItem(uint dwFlags, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
        [PreserveSig] int PostNewItem(uint dwFlags, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, [MarshalAs(UnmanagedType.LPWStr)] string pszTemplateName, uint dwFileAttributes, int hrNew, IShellItem psiNewItem);
        [PreserveSig] int UpdateProgress(uint iWorkTotal, uint iWorkSoFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}
