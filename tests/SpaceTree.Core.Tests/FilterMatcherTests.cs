namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class FilterMatcherTests
{
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void given_empty_pattern_when_created_then_null(string? pattern) =>
        Assert.IsNull(FilterMatcher.Create(pattern));

    [TestMethod]
    public void given_plain_pattern_when_matching_then_any_part_of_the_name_matches()
    {
        var matcher = FilterMatcher.Create("port")!;

        Assert.IsTrue(matcher.IsMatch("report.docx"));
        Assert.IsFalse(matcher.IsMatch("notes.txt"));
    }

    [TestMethod]
    public void given_pattern_with_padding_when_created_then_it_is_trimmed()
    {
        var matcher = FilterMatcher.Create("  port ")!;

        Assert.AreEqual("port", matcher.Pattern);
        Assert.IsTrue(matcher.IsMatch("report"));
    }

    [TestMethod]
    public void given_different_case_when_matching_then_it_matches()
    {
        Assert.IsTrue(FilterMatcher.Create("REPORT")!.IsMatch("Report.docx"));
        Assert.IsTrue(FilterMatcher.Create("*.JPG")!.IsMatch("holiday.jpg"));
    }

    [TestMethod]
    public void given_star_when_matching_then_it_stands_for_any_run_of_characters()
    {
        var matcher = FilterMatcher.Create("a*z")!;

        Assert.IsTrue(matcher.IsMatch("az"));
        Assert.IsTrue(matcher.IsMatch("a-and-z"));
        Assert.IsFalse(matcher.IsMatch("a-and-z!"));
    }

    [TestMethod]
    public void given_question_mark_when_matching_then_it_stands_for_exactly_one_character()
    {
        var matcher = FilterMatcher.Create("file?.txt")!;

        Assert.IsTrue(matcher.IsMatch("file1.txt"));
        Assert.IsFalse(matcher.IsMatch("file.txt"));
        Assert.IsFalse(matcher.IsMatch("file12.txt"));
    }

    [TestMethod]
    public void given_wildcard_when_matching_then_the_whole_name_must_match()
    {
        var matcher = FilterMatcher.Create("*.jpg")!;

        Assert.IsTrue(matcher.IsMatch("a.jpg"));
        Assert.IsFalse(matcher.IsMatch("a.jpg.txt"));
    }

    [TestMethod]
    public void given_regex_characters_in_pattern_when_matching_then_they_are_literal()
    {
        Assert.IsTrue(FilterMatcher.Create("a.b")!.IsMatch("a.b"));
        Assert.IsFalse(FilterMatcher.Create("a.b")!.IsMatch("axb"));
        Assert.IsTrue(FilterMatcher.Create("(1)*")!.IsMatch("(1) copy"));
    }

    [TestMethod]
    public void given_wildcard_that_times_out_when_matching_then_it_is_no_match()
    {
        var matcher = FilterMatcher.Create("*a*a*a*a*a*a*a*a*a*a*b", TimeSpan.FromMilliseconds(1))!;

        Assert.IsFalse(matcher.IsMatch(new string('a', 60)));
    }

    [TestMethod]
    public void given_prefix_and_contains_wildcards_when_matching_then_they_are_anchored_as_written()
    {
        Assert.IsFalse(FilterMatcher.Create("ep*")!.IsMatch("Report.docx"));
        Assert.IsTrue(FilterMatcher.Create("rep*")!.IsMatch("REPORT.docx"));
        Assert.IsFalse(FilterMatcher.Create("*port")!.IsMatch("report.docx"));
        Assert.IsTrue(FilterMatcher.Create("*port*")!.IsMatch("report.docx"));
        Assert.IsTrue(FilterMatcher.Create("*")!.IsMatch("anything"));
    }
}
