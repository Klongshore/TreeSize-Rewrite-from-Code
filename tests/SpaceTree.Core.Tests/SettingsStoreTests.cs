namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class SettingsStoreTests
{
    private string _folder = "";

    [TestInitialize]
    public void CreateFolder() => _folder = Path.Combine(Path.GetTempPath(), "settings-" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void DeleteFolder()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string SettingsFile => Path.Combine(_folder, "settings.json");

    private void WriteRaw(string json)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(SettingsFile, json);
    }

    [TestMethod]
    public void given_no_file_when_loaded_then_defaults()
    {
        var settings = new SettingsStore(_folder).Load();

        Assert.AreEqual(new AppSettings(), settings);
        Assert.IsTrue(settings.PaneOpen);
        Assert.AreEqual(0.35, settings.PaneWidthFraction);
        Assert.AreEqual(PaneTab.LargestFiles, settings.PaneTab);
        Assert.IsFalse(settings.LiveUpdates);
        Assert.AreEqual(100, settings.LargestFilesCount);
        Assert.IsEmpty(settings.OpenVolumes);
        Assert.IsNull(settings.SelectedIndexKey);
    }

    [TestMethod]
    public void given_every_field_set_when_saved_then_loaded_it_round_trips()
    {
        var saved = new AppSettings
        {
            PaneOpen = false,
            PaneWidthFraction = 0.5,
            PaneTab = PaneTab.Treemap,
            LiveUpdates = true,
            LargestFilesCount = 500,
            OpenVolumes = [new OpenVolume("NTFS-1", @"C:\"), new OpenVolume("NTFS-2", @"D:\Data")],
            SelectedIndexKey = "NTFS-2",
        };
        var store = new SettingsStore(_folder);

        store.Save(saved);
        var loaded = store.Load();

        Assert.AreEqual(saved.PaneOpen, loaded.PaneOpen);
        Assert.AreEqual(saved.PaneWidthFraction, loaded.PaneWidthFraction);
        Assert.AreEqual(saved.PaneTab, loaded.PaneTab);
        Assert.AreEqual(saved.LiveUpdates, loaded.LiveUpdates);
        Assert.AreEqual(saved.LargestFilesCount, loaded.LargestFilesCount);
        CollectionAssert.AreEqual(saved.OpenVolumes.ToList(), loaded.OpenVolumes.ToList());
        Assert.AreEqual(saved.SelectedIndexKey, loaded.SelectedIndexKey);
    }

    [TestMethod]
    public void given_settings_when_saved_then_enums_are_strings_and_no_temp_file_is_left()
    {
        new SettingsStore(_folder).Save(new AppSettings { PaneTab = PaneTab.FileTypes });

        StringAssert.Contains(File.ReadAllText(SettingsFile), "\"FileTypes\"");
        Assert.IsFalse(File.Exists(SettingsFile + ".tmp"));
    }

    [TestMethod]
    public void given_a_saved_file_when_saved_again_then_it_is_replaced()
    {
        var store = new SettingsStore(_folder);
        store.Save(new AppSettings { LiveUpdates = true });

        store.Save(new AppSettings { LiveUpdates = false });

        Assert.IsFalse(store.Load().LiveUpdates);
    }

    [TestMethod]
    public void given_missing_and_unknown_fields_when_loaded_then_defaults_fill_in_and_unknown_are_ignored()
    {
        WriteRaw("""{ "LiveUpdates": true, "Colour": "blue" }""");

        var settings = new SettingsStore(_folder).Load();

        Assert.IsTrue(settings.LiveUpdates);
        Assert.AreEqual(0.35, settings.PaneWidthFraction);
        Assert.AreEqual(PaneTab.LargestFiles, settings.PaneTab);
    }

    [TestMethod]
    public void given_a_corrupt_file_when_loaded_then_it_becomes_bad_and_defaults_are_returned()
    {
        WriteRaw("{ not json");
        File.WriteAllText(SettingsFile + ".bad", "older");

        var settings = new SettingsStore(_folder).Load();

        Assert.AreEqual(new AppSettings(), settings);
        Assert.IsFalse(File.Exists(SettingsFile));
        Assert.AreEqual("{ not json", File.ReadAllText(SettingsFile + ".bad"));
    }

    [TestMethod]
    public void given_an_unknown_enum_name_when_loaded_then_it_is_treated_as_corrupt()
    {
        WriteRaw("""{ "PaneTab": "Nonsense" }""");

        var settings = new SettingsStore(_folder).Load();

        Assert.AreEqual(new AppSettings(), settings);
        Assert.IsTrue(File.Exists(SettingsFile + ".bad"));
    }

    [TestMethod]
    [DataRow(0.01, 0.2)]
    [DataRow(0.9, 0.7)]
    [DataRow(0.4, 0.4)]
    public void given_a_width_fraction_when_loaded_then_it_is_clamped(double stored, double expected)
    {
        WriteRaw($$"""{ "PaneWidthFraction": {{stored.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }""");

        Assert.AreEqual(expected, new SettingsStore(_folder).Load().PaneWidthFraction);
    }

    [TestMethod]
    [DataRow(100, 100)]
    [DataRow(500, 500)]
    [DataRow(1000, 1000)]
    [DataRow(7, 100)]
    [DataRow(-1, 100)]
    public void given_a_largest_files_count_when_loaded_then_only_the_offered_counts_survive(int stored, int expected)
    {
        WriteRaw($$"""{ "LargestFilesCount": {{stored}} }""");

        Assert.AreEqual(expected, new SettingsStore(_folder).Load().LargestFilesCount);
    }

    [TestMethod]
    public void given_null_open_volumes_when_loaded_then_the_list_is_empty()
    {
        WriteRaw("""{ "OpenVolumes": null }""");

        Assert.IsEmpty(new SettingsStore(_folder).Load().OpenVolumes);
    }

    [TestMethod]
    public void given_a_numeric_enum_when_loaded_then_it_is_treated_as_corrupt()
    {
        WriteRaw("""{ "PaneTab": 99 }""");

        Assert.AreEqual(new AppSettings(), new SettingsStore(_folder).Load());
        Assert.IsTrue(File.Exists(SettingsFile + ".bad"));
    }

    [TestMethod]
    public void given_a_folder_where_the_file_should_be_when_loaded_then_defaults_are_returned()
    {
        Directory.CreateDirectory(SettingsFile);

        Assert.AreEqual(new AppSettings(), new SettingsStore(_folder).Load());
    }
}
