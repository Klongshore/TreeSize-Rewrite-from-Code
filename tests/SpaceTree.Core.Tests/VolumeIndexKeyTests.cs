namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class VolumeIndexKeyTests
{
    [TestMethod]
    public void given_a_file_system_and_serial_when_formatted_then_the_key_is_file_system_dash_upper_hex_serial()
    {
        Assert.AreEqual("NTFS-1A2B3C4D", VolumeIndexKey.Format("NTFS", 0x1A2B3C4D));
        Assert.AreEqual("exFAT-BEEF", VolumeIndexKey.Format("exFAT", 0xBEEF));
    }

    [TestMethod]
    public void given_the_same_stick_at_two_drive_letters_when_keyed_then_both_keys_match_and_contain_no_drive_letter()
    {
        // The key is built only from what the Volume says about itself, so the drive letter can't leak in.
        var keyAtE = VolumeIndexKey.Format("exFAT", 0x5E6F7081);
        var keyAtF = VolumeIndexKey.Format("exFAT", 0x5E6F7081);

        Assert.AreEqual(keyAtE, keyAtF);
        Assert.DoesNotContain(":", keyAtE);
        Assert.DoesNotContain(@"\", keyAtE);
    }
}
