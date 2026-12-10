using System.Runtime.InteropServices;

namespace SpaceTree.Scanners.Tests;

/// <summary>Counts and empties the Recycle Bin of one Volume. <see cref="Empty"/> only ever works on the test Volume.</summary>
public static partial class RecycleBin
{
    private const uint NoConfirmationNoProgressNoSound = 0x7;

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    /// <summary>How many Items are in the Recycle Bin of the Volume at <paramref name="root"/>, e.g. <c>T:\</c>.</summary>
    public static long ItemCount(string root)
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        Marshal.ThrowExceptionForHR(SHQueryRecycleBinW(root, ref info));
        return info.i64NumItems;
    }

    /// <summary>Empties the Recycle Bin of the test Volume, without asking. Throws for any Volume not labelled STTEST.</summary>
    public static void Empty(string root)
    {
        EnsureTestVolume(root);
        var hr = SHEmptyRecycleBinW(IntPtr.Zero, root, NoConfirmationNoProgressNoSound);
        // An already-empty bin reports S_OK, E_UNEXPECTED or "not found", depending on the Windows version.
        if (hr < 0 && hr is not (unchecked((int)0x8000FFFF) or unchecked((int)0x80070002) or unchecked((int)0x80070003)))
        {
            Marshal.ThrowExceptionForHR(hr);
        }
    }

    /// <summary>Throws unless <paramref name="root"/> is on a Volume labelled <see cref="NtfsFixture.VolumeLabel"/>.</summary>
    internal static void EnsureTestVolume(string root)
    {
        string label;
        try
        {
            label = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).VolumeLabel;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Can't read the label of \"{root}\"; refusing to empty its Recycle Bin.", ex);
        }

        if (label != NtfsFixture.VolumeLabel)
        {
            throw new InvalidOperationException(
                $"\"{root}\" is labelled \"{label}\", not \"{NtfsFixture.VolumeLabel}\"; refusing to empty its Recycle Bin.");
        }
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHQueryRecycleBinW(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHEmptyRecycleBinW(IntPtr hwnd, string pszRootPath, uint dwFlags);
}
