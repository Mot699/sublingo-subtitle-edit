using System.Text.Json.Nodes;
using Xunit;

namespace SubLingo.SubtitleEdit.Tests;

public class SubtitleLinesTests
{
    [Theory]
    [InlineData("Hello", true)]
    [InlineData("<i>Hello</i>", true)]
    [InlineData("你好", true)]
    [InlineData("{\\an8}Où ?", true)]
    [InlineData("", false)]
    [InlineData("  \n ", false)]
    [InlineData("<i></i>", false)]
    [InlineData("♪ ♪", false)]
    [InlineData("- 1984", false)]
    [InlineData("one\\Ntwo", true)]
    [InlineData("1\\N2", false)]
    [InlineData("{\\p1}m 0 0 l 100 0", false)]
    public void Only_lines_with_words_are_sent(string text, bool expected) =>
        Assert.Equal(expected, SubtitleLines.IsTranslatable(text, isComment: false));

    [Fact]
    public void Comments_are_left_alone() => Assert.False(SubtitleLines.IsTranslatable("Hello", isComment: true));

    [Fact]
    public void The_selection_decides_which_lines_are_picked()
    {
        var paragraphs = Requests.Make("run", ["a", "1", "b", "c", "d"]).Paragraphs!;
        Assert.Equal(new[] { 0, 2, 3, 4 }, SubtitleLines.Pick(paragraphs, []));
        Assert.Equal(new[] { 2, 4 }, SubtitleLines.Pick(paragraphs, [1, 2, 4, 99]));
        Assert.Equal(new[] { 3, 4 }, SubtitleLines.Pick(paragraphs, [3], toEnd: true));
        Assert.Equal(new[] { 0, 2, 3, 4 }, SubtitleLines.Pick(paragraphs, [], toEnd: true));
        Assert.Empty(SubtitleLines.Pick(paragraphs, [1]));
    }

    [Fact]
    public void Missing_lines_are_named_the_way_Subtitle_Edit_numbers_them()
    {
        Assert.Equal("2-4, 9", SubtitleLines.Missing([0, 1, 3, 4, 8], ["a", null, null, "b", null]));
        Assert.Equal("", SubtitleLines.Missing([0], ["a"]));
    }

    [Fact]
    public void Only_the_text_of_finished_lines_changes()
    {
        var paragraphs = Requests.Make("run", ["a", "b", "c"]).Paragraphs!;
        var result = SubtitleLines.Apply(paragraphs, [0, 2], ["A", null], OutputMode.Replace);
        Assert.Equal(new[] { "A", "b", "c" }, result.Select(SubtitleLines.TextOf));
        Assert.Equal("a", SubtitleLines.TextOf(paragraphs[0])); // the request is not touched
        var expected = (JsonObject)paragraphs[0]!.DeepClone();
        expected["text"] = "A";
        Assert.True(JsonNode.DeepEquals(expected, result[0])); // unknown fields survive
    }

    [Theory]
    [InlineData("Hi", "Hola", (int)OutputMode.OriginalOnTop, "Hi|Hola")]
    [InlineData("Hi", "Hola", (int)OutputMode.TranslationOnTop, "Hola|Hi")]
    [InlineData("{\\an8}Hi", "{\\an8}Hola", (int)OutputMode.OriginalOnTop, "{\\an8}Hi|Hola")]
    [InlineData("{\\an8}Hi", "Hola", (int)OutputMode.OriginalOnTop, "{\\an8}Hi|Hola")]
    [InlineData("a|b", "c\nd", (int)OutputMode.Replace, "c|d")]
    public void Line_breaks_and_positions_survive(string original, string translated, int mode, string expected)
    {
        foreach (var newLine in new[] { "\r\n", "\n" })
        {
            // A line without a break uses the platform's own, as Subtitle Edit does.
            var used = original.Contains('|') ? newLine : Environment.NewLine;
            var paragraphs = Requests.Make("run", [original.Replace("|", newLine)]).Paragraphs!;
            var result = SubtitleLines.Apply(paragraphs, [0], [translated], (OutputMode)mode);
            Assert.Equal(expected.Replace("|", used), SubtitleLines.TextOf(result[0]));
        }
    }

    [Fact]
    public void Windows_line_breaks_are_sent_as_plain_ones() => Assert.Equal("a\nb", SubtitleLines.ToApi("a\r\nb"));
}
