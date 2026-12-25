using WinFileOrganizer.Core;
using Xunit;

namespace WinFileOrganizer.Tests;

public sealed class SafetyTests
{
    [Theory]
    [InlineData("sorted", "../outside.txt")]
    [InlineData("../outside", "{name}")]
    [InlineData("sorted", "{unknown}.txt")]
    public async Task Unsafe_templates_cannot_move_files(string target, string template)
    {
        var temp = Path.Combine(Path.GetTempPath(), "WinFileOrganizer.Safety-" + Guid.NewGuid().ToString("N"));
        var inbox = Directory.CreateDirectory(Path.Combine(temp, "inbox")).FullName;
        try
        {
            var path = Path.Combine(inbox, "original.txt");
            await File.WriteAllTextAsync(path, "original");
            var engine = new RuleEngine(Path.Combine(temp, "journal.json"));
            var rule = new SortRule
            {
                IsEnabled = true, Name = "Unsafe", Action = RuleAction.Move,
                DestinationDirectory = target, PathTemplate = template
            };
            var result = await engine.ProcessAsync(path, [rule], false);
            Assert.Equal(LogKind.Failed, result?.Kind);
            Assert.Equal("original", await File.ReadAllTextAsync(path));
            Assert.False(Directory.Exists(Path.Combine(temp, "outside")));
            Assert.False(Directory.Exists(Path.Combine(inbox, "sorted")));
            Assert.False(engine.CanUndo);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
