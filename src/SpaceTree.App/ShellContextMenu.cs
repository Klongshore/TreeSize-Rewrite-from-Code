using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>What the user did with the Windows right-click menu.</summary>
internal enum ShellMenuOutcome
{
    /// <summary>The Windows menu couldn't be built (or an API failed before it showed): show the WPF menu instead.</summary>
    Unavailable,

    /// <summary>The menu was closed without choosing anything.</summary>
    Dismissed,

    /// <summary>The app's own Show in tree item.</summary>
    ShowInTree,

    /// <summary>The app's own Refresh item.</summary>
    Refresh,

    /// <summary>The app's own Copy path item.</summary>
    CopyPath,

    /// <summary>The app's own Recycle… item.</summary>
    Recycle,

    /// <summary>The app's own Delete permanently… item.</summary>
    PermanentDelete,

    /// <summary>The app's own Export this folder… item.</summary>
    ExportFolder,

    /// <summary>A command from the Windows menu was invoked: Refresh the parent folders.</summary>
    ShellCommandRan,
}

/// <summary>
/// The real Windows right-click menu (<c>IContextMenu</c>) for Items that share a parent folder, with the app's own
/// items on top and the shell's Delete taken out. Hand-written COM interfaces, as in <see cref="SpaceTree.Scanners.ShellOperations"/>.
/// Must run on the UI (STA) thread. Windows-only.
/// </summary>
internal static class ShellContextMenu
{
    private const int FirstShellId = 1000;
    private const int LastShellId = 0x7FFF;
    private const int RefreshId = 1;
    private const int CopyPathId = 2;
    private const int RecycleId = 3;
    private const int PermanentDeleteId = 5;
    private const int ShowInTreeId = 4;
    private const int ExportFolderId = 6;

    private const uint CMF_CANRENAME = 0x10;
    private const uint CMF_EXTENDEDVERBS = 0x100;
    private const uint GCS_VERBW = 4;
    private const uint CMIC_MASK_UNICODE = 0x4000;
    private const uint CMIC_MASK_PTINVOKE = 0x20000000;
    private const int SW_SHOWNORMAL = 1;

    private const uint MF_BYCOMMAND = 0x0;
    private const uint MF_BYPOSITION = 0x400;
    private const uint MF_STRING = 0x0;
    private const uint MF_GRAYED = 0x1;
    private const uint MF_SEPARATOR = 0x800;
    private const uint TPM_RIGHTBUTTON = 0x2;
    private const uint TPM_RETURNCMD = 0x100;

    private const int WM_DRAWITEM = 0x2B;
    private const int WM_MEASUREITEM = 0x2C;
    private const int WM_INITMENUPOPUP = 0x117;
    private const int WM_MENUCHAR = 0x120;

    private static readonly Guid ShellFolderIid = new("000214e6-0000-0000-c000-000000000046");
    private static readonly Guid ContextMenuIid = new("000214e4-0000-0000-c000-000000000046");

    /// <summary>
    /// Shows the menu for <paramref name="paths"/> (all in one folder) at the screen point (<paramref name="x"/>,
    /// <paramref name="y"/>) and runs a Windows command if one is chosen. Never throws: a failure before the menu
    /// shows gives <see cref="ShellMenuOutcome.Unavailable"/>, so the caller can show the WPF menu; a failure while
    /// running a command is logged and counts as a command that ran.
    /// </summary>
    public static ShellMenuOutcome Show(HwndSource window, IReadOnlyList<string> paths, int x, int y, bool extendedVerbs, bool recycleEnabled, bool permanentDeleteEnabled, bool showRefresh = true, bool showInTree = false, bool? exportFolder = null)
    {
        var pidls = new List<IntPtr>();
        var hmenu = IntPtr.Zero;
        object? menuObject = null;
        IShellFolder? folder = null;
        try
        {
            var hwnd = window.Handle;
            var children = new IntPtr[paths.Count];
            for (var i = 0; i < paths.Count; i++)
            {
                Marshal.ThrowExceptionForHR(SHParseDisplayName(paths[i], IntPtr.Zero, out var pidl, 0, out _));
                pidls.Add(pidl);
                var iid = ShellFolderIid;
                Marshal.ThrowExceptionForHR(SHBindToParent(pidl, in iid, out var folderPointer, out children[i]));
                try
                {
                    // The first Item's parent folder serves them all: they share one parent.
                    folder ??= (IShellFolder)Marshal.GetObjectForIUnknown(folderPointer);
                }
                finally
                {
                    Marshal.Release(folderPointer);
                }
            }

            var menuIid = ContextMenuIid;
            Marshal.ThrowExceptionForHR(folder!.GetUIObjectOf(hwnd, (uint)children.Length, children, ref menuIid, IntPtr.Zero, out var menuPointer));
            try
            {
                menuObject = Marshal.GetObjectForIUnknown(menuPointer);
            }
            finally
            {
                Marshal.Release(menuPointer);
            }

            var menu = (IContextMenu)menuObject;
            var menu2 = menuObject as IContextMenu2;
            var menu3 = menuObject as IContextMenu3;

            hmenu = CreatePopupMenu();
            if (hmenu == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreatePopupMenu failed.");
            }

            var hr = menu.QueryContextMenu(hmenu, 0, FirstShellId, LastShellId, CMF_CANRENAME | (extendedVerbs ? CMF_EXTENDEDVERBS : 0));
            Marshal.ThrowExceptionForHR(hr);
            RemoveDelete(menu, hmenu, hr & 0xFFFF);
            InsertOwnItems(hmenu, recycleEnabled, permanentDeleteEnabled, showRefresh, showInTree, exportFolder);

            var chosen = Track(window, menu2, menu3, hmenu, x, y);
            return chosen switch
            {
                0 => ShellMenuOutcome.Dismissed,
                ShowInTreeId => ShellMenuOutcome.ShowInTree,
                RefreshId => ShellMenuOutcome.Refresh,
                CopyPathId => ShellMenuOutcome.CopyPath,
                RecycleId => ShellMenuOutcome.Recycle,
                PermanentDeleteId => ShellMenuOutcome.PermanentDelete,
                ExportFolderId => ShellMenuOutcome.ExportFolder,
                _ when chosen >= FirstShellId => Invoke(menu, hwnd, chosen - FirstShellId, x, y),
                _ => ShellMenuOutcome.Dismissed,
            };
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Windows right-click menu unavailable: {ex}");
            return ShellMenuOutcome.Unavailable;
        }
        finally
        {
            if (hmenu != IntPtr.Zero)
            {
                DestroyMenu(hmenu);
            }

            if (menuObject is not null)
            {
                Marshal.FinalReleaseComObject(menuObject);
            }

            if (folder is not null)
            {
                Marshal.FinalReleaseComObject(folder);
            }

            foreach (var pidl in pidls)
            {
                CoTaskMemFree(pidl);
            }
        }
    }

    /// <summary>Takes the shell's own Delete item out, so nothing is deleted without the app's confirmation.</summary>
    private static void RemoveDelete(IContextMenu menu, IntPtr hmenu, int idCount)
    {
        var buffer = Marshal.AllocCoTaskMem(520 * sizeof(char));
        try
        {
            for (var offset = 0; offset < idCount; offset++)
            {
                try
                {
                    // Not every item has a verb: a failure just means this one stays.
                    Marshal.WriteInt16(buffer, 0, 0);
                    if (menu.GetCommandString((UIntPtr)(uint)offset, GCS_VERBW, IntPtr.Zero, buffer, 520) >= 0
                        && ShellMenuPolicy.IsRemovedVerb(Marshal.PtrToStringUni(buffer)))
                    {
                        DeleteMenu(hmenu, (uint)(FirstShellId + offset), MF_BYCOMMAND);
                    }
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
                {
                    Debug.WriteLine($"No verb for shell menu command {offset}: {ex.Message}");
                }
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(buffer);
        }
    }

    /// <summary>The app's own items at the top (ids 1 to 6), then a separator: Show in tree, Refresh, Copy path, Export this folder… (tree only; <paramref name="exportFolder"/> null hides it, false greys it), Recycle…, Delete permanently….</summary>
    private static void InsertOwnItems(IntPtr hmenu, bool recycleEnabled, bool permanentDeleteEnabled, bool showRefresh, bool showInTree, bool? exportFolder)
    {
        uint position = 0;
        if (showInTree)
        {
            InsertMenuW(hmenu, position++, MF_BYPOSITION | MF_STRING, (UIntPtr)ShowInTreeId, "Show in &tree");
        }

        if (showRefresh)
        {
            InsertMenuW(hmenu, position++, MF_BYPOSITION | MF_STRING, (UIntPtr)RefreshId, "&Refresh");
        }

        InsertMenuW(hmenu, position++, MF_BYPOSITION | MF_STRING, (UIntPtr)CopyPathId, "Copy &path");
        if (exportFolder is { } exportEnabled)
        {
            InsertMenuW(hmenu, position++, MF_BYPOSITION | MF_STRING | (exportEnabled ? 0 : MF_GRAYED), (UIntPtr)ExportFolderId, "&Export this folder…");
        }

        InsertMenuW(hmenu, position++, MF_BYPOSITION | MF_STRING | (recycleEnabled ? 0 : MF_GRAYED), (UIntPtr)RecycleId, "Re&cycle…");
        InsertMenuW(hmenu, position++, MF_BYPOSITION | MF_STRING | (permanentDeleteEnabled ? 0 : MF_GRAYED), (UIntPtr)PermanentDeleteId, "Delete &permanently…");
        InsertMenuW(hmenu, position, MF_BYPOSITION | MF_SEPARATOR, UIntPtr.Zero, null);
    }

    /// <summary>
    /// Shows the menu and returns the chosen id (0 for none). While it is open, the menu messages go to the shell
    /// extension, or "Send to" and "Open with" stay empty.
    /// </summary>
    private static int Track(HwndSource window, IContextMenu2? menu2, IContextMenu3? menu3, IntPtr hmenu, int x, int y)
    {
        IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg is not (WM_INITMENUPOPUP or WM_DRAWITEM or WM_MEASUREITEM or WM_MENUCHAR))
            {
                return IntPtr.Zero;
            }

            try
            {
                if (menu3 is not null && menu3.HandleMenuMsg2((uint)msg, wParam, lParam, out var result) >= 0)
                {
                    handled = true;
                    return result;
                }

                if (menu2 is not null && menu2.HandleMenuMsg((uint)msg, wParam, lParam) >= 0)
                {
                    handled = true;
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                Debug.WriteLine($"Shell menu message {msg:X} failed: {ex.Message}");
            }

            return IntPtr.Zero;
        }

        window.AddHook(Hook);
        try
        {
            return (int)TrackPopupMenuEx(hmenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, x, y, window.Handle, IntPtr.Zero);
        }
        finally
        {
            window.RemoveHook(Hook);
        }
    }

    private static ShellMenuOutcome Invoke(IContextMenu menu, IntPtr hwnd, int offset, int x, int y)
    {
        try
        {
            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                fMask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE,
                hwnd = hwnd,
                lpVerb = (IntPtr)offset,
                lpVerbW = (IntPtr)offset,
                nShow = SW_SHOWNORMAL,
                ptInvokeX = x,
                ptInvokeY = y,
            };
            var hr = menu.InvokeCommand(ref info);
            if (hr < 0)
            {
                Debug.WriteLine($"Shell command {offset} failed: 0x{hr:X8}");
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            Debug.WriteLine($"Shell command {offset} threw: {ex}");
        }

        return ShellMenuOutcome.ShellCommandRan;
    }

    /// <summary>The screen position of the mouse cursor, for a menu opened by a right-click.</summary>
    public static (int X, int Y) CursorPosition()
    {
        GetCursorPos(out var point);
        return (point.X, point.Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        public IntPtr lpParameters;
        public IntPtr lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr lpTitle;
        public IntPtr lpVerbW;
        public IntPtr lpParametersW;
        public IntPtr lpDirectoryW;
        public IntPtr lpTitleW;
        public int ptInvokeX;
        public int ptInvokeY;
    }

    [ComImport, Guid("000214e6-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, out uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
        [PreserveSig] int EnumObjects(IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
        [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetAttributesOf(uint cidl, IntPtr apidl, ref uint rgfInOut);
        [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IntPtr[] apidl, ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);
        [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint uFlags, IntPtr pName);
        [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName, uint uFlags, out IntPtr ppidlOut);
    }

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        // IContextMenu's methods come first in the vtable.
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        // IContextMenu's and IContextMenu2's methods come first in the vtable.
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
        [PreserveSig] int HandleMenuMsg2(uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr plResult);
    }

#pragma warning disable SYSLIB1054 // Plain P/Invokes kept next to the COM ones; the interop here is small and not trimmed.
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHBindToParent(IntPtr pidl, in Guid riid, out IntPtr ppv, out IntPtr ppidlLast);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoTaskMemFree(IntPtr pv);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteMenu(IntPtr hMenu, uint uPosition, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InsertMenuW(IntPtr hMenu, uint uPosition, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);
#pragma warning restore SYSLIB1054
}
