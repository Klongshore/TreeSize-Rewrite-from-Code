using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SpaceTree.Scanners.Tests;

/// <summary>
/// Builds <see cref="FixtureLayout"/> on the test NTFS Volume named by <c>SPACETREE_TEST_VOLUME</c> (the CI job
/// creates it from a VHDX). Call <see cref="Build"/> from a <c>[ClassInitialize]</c> of a class tagged
/// <c>[TestCategory("NtfsVolume")]</c>. Needs administrator rights (symbolic links, compression, sparse files).
/// </summary>
public static partial class NtfsFixture
{
    public const string VolumeVariable = "SPACETREE_TEST_VOLUME";
    public const string FolderName = "fixture";
    public const string VolumeLabel = "STTEST";

    private static readonly SecurityIdentifier Everyone = new(WellKnownSidType.WorldSid, null);

    /// <summary>
    /// Deletes and recreates the fixture folder, so it can run any number of times on the same Volume.
    /// Calls <see cref="Assert.Inconclusive(string)"/> when no test Volume is configured (fails instead on GitHub Actions,
    /// so CI can't go green without running these tests), and refuses any Volume not labelled <see cref="VolumeLabel"/>.
    /// </summary>
    /// <returns>The fixture folder's full path, e.g. <c>T:\fixture</c>.</returns>
    public static string Build()
    {
        var root = Path.Combine(VolumeRoot(), FolderName);
        Delete(root);
        Create(root);
        return root;
    }

    /// <summary>
    /// The test Volume's root, e.g. <c>T:\</c>. Calls <see cref="Assert.Inconclusive(string)"/> when no test Volume is
    /// configured (fails instead on GitHub Actions), and fails for any Volume not labelled <see cref="VolumeLabel"/>.
    /// </summary>
    public static string VolumeRoot()
    {
        var volume = Environment.GetEnvironmentVariable(VolumeVariable);
        if (string.IsNullOrWhiteSpace(volume))
        {
            var message = $"{VolumeVariable} is not set; NtfsVolume tests need a test NTFS Volume (see the Windows CI job).";
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            {
                Assert.Fail(message);
            }

            Assert.Inconclusive(message);
        }

        // "T:" alone would mean T:'s current directory, so always work from the Volume's root.
        var volumeRoot = Path.GetFullPath(volume.TrimEnd('\\') + @"\");
        var label = new DriveInfo(volumeRoot).VolumeLabel;
        if (label != VolumeLabel)
        {
            Assert.Fail($"{VolumeVariable}={volume} is labelled \"{label}\", not \"{VolumeLabel}\"; refusing to write to it.");
        }

        return volumeRoot;
    }

    private static void Delete(string root)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        var denied = Path.Combine(root, FixtureLayout.DeniedFolder);
        if (Directory.Exists(denied))
        {
            SetDenyListToEveryone(denied, deny: false);
        }

        foreach (var link in new[] { FixtureLayout.Junction, FixtureLayout.SymbolicLink })
        {
            var path = Path.Combine(root, link);
            if (Directory.Exists(path))
            {
                Directory.Delete(path); // removes the Link itself, never its target
            }
        }

        Directory.Delete(ExtendedPath(root), recursive: true);
    }

    private static void Create(string root)
    {
        Directory.CreateDirectory(root);

        foreach (var size in FixtureLayout.Sizes)
        {
            WriteFile(Path.Combine(root, FixtureLayout.SizeFile(size)), size);
        }

        WriteFile(Path.Combine(root, FixtureLayout.TinyFile), FixtureLayout.TinyFileSize);

        var hardLinkTarget = Path.Combine(root, FixtureLayout.HardLinkTarget);
        var hardLink = Path.Combine(root, FixtureLayout.HardLink);
        WriteFile(hardLinkTarget, FixtureLayout.OneMegabyte);
        Directory.CreateDirectory(Path.GetDirectoryName(hardLink)!);
        if (!CreateHardLink(hardLink, hardLinkTarget, 0))
        {
            throw new IOException($"CreateHardLinkW failed for {hardLink}", Marshal.GetHRForLastWin32Error());
        }

        var sizes = Path.Combine(root, FixtureLayout.SizesFolder);
        Run("cmd.exe", $"/c mklink /J \"{Path.Combine(root, FixtureLayout.Junction)}\" \"{sizes}\"");
        Directory.CreateSymbolicLink(Path.Combine(root, FixtureLayout.SymbolicLink), sizes);

        var compressed = Path.Combine(root, FixtureLayout.CompressedFile);
        File.WriteAllBytes(compressed, new byte[FixtureLayout.OneMegabyte]);
        Run("compact.exe", $"/c \"{compressed}\"");

        CreateSparseFile(Path.Combine(root, FixtureLayout.SparseFile));

        WriteFile(Path.Combine(root, FixtureLayout.DeniedFile), FixtureLayout.DeniedFileSize);
        SetDenyListToEveryone(Path.Combine(root, FixtureLayout.DeniedFolder), deny: true);

        // Over 260 characters, so it needs the \\?\ prefix.
        WriteFile(ExtendedPath(Path.Combine(root, FixtureLayout.LongFile)), FixtureLayout.LongFileSize);
    }

    /// <summary>Writes a file of exactly <paramref name="length"/> bytes; the last byte is written so the file isn't sparse.</summary>
    private static void WriteFile(string path, long length)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        stream.SetLength(length);
        if (length > 0)
        {
            stream.Position = length - 1;
            stream.WriteByte(1);
        }
    }

    /// <summary>A file of <see cref="FixtureLayout.SparseFileSize"/> bytes with only the first 64 KB allocated.</summary>
    private static void CreateSparseFile(string path)
    {
        // Mark the file sparse while it is still empty, so extending it never allocates the full 100 MB.
        File.WriteAllBytes(path, []);
        Run("fsutil.exe", $"sparse setflag \"{path}\"");
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write))
        {
            var written = new byte[FixtureLayout.SparseFileWrittenBytes];
            Array.Fill(written, (byte)0xAB);
            stream.Write(written);
            stream.SetLength(FixtureLayout.SparseFileSize);
        }

        var rest = FixtureLayout.SparseFileSize - FixtureLayout.SparseFileWrittenBytes;
        Run("fsutil.exe", $"sparse setrange \"{path}\" {FixtureLayout.SparseFileWrittenBytes} {rest}");
    }

    /// <summary>Adds or removes a Deny ListDirectory entry for Everyone, which refuses even administrators.</summary>
    private static void SetDenyListToEveryone(string folder, bool deny)
    {
        var directory = new DirectoryInfo(folder);
        var security = directory.GetAccessControl();
        var rule = new FileSystemAccessRule(Everyone, FileSystemRights.ListDirectory, AccessControlType.Deny);
        if (deny)
        {
            security.AddAccessRule(rule);
        }
        else
        {
            security.RemoveAccessRuleAll(rule);
        }

        directory.SetAccessControl(security);
    }

    private static void Run(string fileName, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} {arguments} exited with {process.ExitCode}: {output.Result}{error}");
        }
    }

    private static string ExtendedPath(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : @"\\?\" + path;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string fileName, string existingFileName, nint securityAttributes);
}
