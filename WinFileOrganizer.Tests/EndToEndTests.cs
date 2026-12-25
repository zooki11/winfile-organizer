using WinFileOrganizer.Core;
using System.IO.Compression;
using System.Text;
using System.Globalization;
using Xunit;

namespace WinFileOrganizer.Tests;

public sealed class EndToEndTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "WinFileOrganizer.Tests-" + Guid.NewGuid().ToString("N"));
    public EndToEndTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    private string Write(string relative, string body)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, body);
        return path;
    }

    private RuleEngine Engine() => new(Path.Combine(root, "journal.json"));
    private static SortRule Rule(RuleAction action = RuleAction.Move) => new()
    {
        Name = "Documents", IsEnabled = true, Extensions = [".txt"],
        Action = action, DestinationDirectory = "sorted", PathTemplate = "{name}"
    };

    [Fact]
    public void Matches_combined_filters_and_rejects_nonmatching_files()
    {
        var path = Write("invoice-42.TXT", "abcd");
        var when = new DateTime(2024, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, when);
        var file = new FileInfo(path);
        var rule = Rule() with
        {
            NamePattern = "invoice-??.*", NameMatchMode = NameMatchMode.Glob,
            MinBytes = 3, MaxBytes = 5, ModifiedFromUtc = when.AddDays(-1), ModifiedToUtc = when.AddDays(1)
        };
        Assert.True(RuleEngine.Matches(file, rule));
        Assert.False(RuleEngine.Matches(file, rule with { Extensions = [".pdf"] }));
        Assert.False(RuleEngine.Matches(file, rule with { MinBytes = 5 }));
        Assert.False(RuleEngine.Matches(file, rule with { MaxBytes = 3 }));
        Assert.False(RuleEngine.Matches(file, rule with { ModifiedFromUtc = when.AddMinutes(1) }));
        Assert.False(RuleEngine.Matches(file, rule with { ModifiedToUtc = when.AddMinutes(-1) }));
        Assert.False(RuleEngine.Matches(file, rule with { NamePattern = "receipt-*" }));
        Assert.False(RuleEngine.Matches(file, rule with { IsEnabled = false }));
        var regex = rule with { NameMatchMode = NameMatchMode.Regex, NamePattern = @"^invoice-\d{2}\.TXT$" };
        Assert.True(RuleEngine.Matches(file, regex));
        Assert.False(RuleEngine.Matches(file, regex with { NamePattern = @"^invoice-\d{3}\.TXT$" }));
    }

    [Fact]
    public async Task Dry_run_reports_date_template_without_creating_destination()
    {
        var file = Write("draft.txt", "original");
        File.SetLastWriteTimeUtc(file, new DateTime(2024, 3, 18, 12, 0, 0, DateTimeKind.Utc));
        var engine = Engine();
        var result = Assert.IsType<JournalEntry>(await engine.ProcessAsync(file,
            [Rule() with { PathTemplate = "{yyyy}-{MM}/{name}" }], true));
        Assert.Equal(LogKind.Planned, result.Kind);
        Assert.Equal(Path.Combine(root, "sorted", "2024-03", "draft.txt"), result.DestinationPath);
        Assert.Equal("original", File.ReadAllText(file));
        Assert.False(Directory.Exists(Path.Combine(root, "sorted")));
        Assert.False(engine.CanUndo);
        Assert.Contains(engine.Journal, e => e.Kind == LogKind.Planned);
    }

    [Fact]
    public async Task Preview_reserves_distinct_paths_for_same_name_from_two_folders()
    {
        var first = Write("first/report.txt", "first source");
        var second = Write("second/report.txt", "second source");
        var engine = Engine();
        var output = Path.Combine(root, "output");
        var rules = new[] { Rule() with { DestinationDirectory = output } };
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan1 = Assert.IsType<SortPlan>(engine.PlanFile(first, rules, reserved));
        var plan2 = Assert.IsType<SortPlan>(engine.PlanFile(second, rules, reserved));
        Assert.Equal(Path.Combine(output, "report.txt"), plan1.DestinationPath);
        Assert.Equal(Path.Combine(output, "report (1).txt"), plan2.DestinationPath);
        Assert.Equal(LogKind.Planned, (await engine.ApplyAsync(plan1, true)).Kind);
        Assert.Equal(LogKind.Planned, (await engine.ApplyAsync(plan2, true)).Kind);
        Assert.False(Directory.Exists(output));
        Assert.True(File.Exists(first));
        Assert.True(File.Exists(second));
    }

    [Fact]
    public async Task Collision_keeps_existing_content_and_undo_survives_reload()
    {
        var file = Write("report.txt", "source");
        var taken = Write("sorted/report.txt", "existing");
        var applied = Assert.IsType<JournalEntry>(await Engine().ProcessAsync(file, [Rule()], false));
        Assert.Equal(LogKind.Applied, applied.Kind);
        Assert.NotEqual(taken, applied.DestinationPath);
        Assert.Equal("existing", File.ReadAllText(taken));
        Assert.Equal("source", File.ReadAllText(applied.DestinationPath!));
        Assert.False(File.Exists(file));

        var reloaded = Engine();
        Assert.True(reloaded.CanUndo);
        Assert.Equal(LogKind.Undone, (await reloaded.UndoAsync())?.Kind);
        Assert.Equal("source", File.ReadAllText(file));
        Assert.Equal("existing", File.ReadAllText(taken));
        Assert.False(File.Exists(applied.DestinationPath));
        Assert.False(Engine().CanUndo);
    }

    [Theory]
    [InlineData(RuleAction.Move, false)]
    [InlineData(RuleAction.Copy, true)]
    [InlineData(RuleAction.Rename, false)]
    public async Task Actions_restore_original_location(RuleAction action, bool sourceRemains)
    {
        var original = Write("report.txt", "content");
        var engine = Engine();
        var rule = Rule(action) with
        {
            DestinationDirectory = action == RuleAction.Rename ? "" : "sorted",
            PathTemplate = "final-{name}"
        };
        var applied = Assert.IsType<JournalEntry>(await engine.ProcessAsync(original, [rule], false));
        Assert.Equal(LogKind.Applied, applied.Kind);
        Assert.Equal(Path.Combine(action == RuleAction.Rename ? root : Path.Combine(root, "sorted"), "final-report.txt"), applied.DestinationPath);
        Assert.Equal(sourceRemains, File.Exists(original));
        Assert.Equal("content", File.ReadAllText(applied.DestinationPath!));
        Assert.Equal(LogKind.Undone, (await engine.UndoAsync())?.Kind);
        Assert.Equal("content", File.ReadAllText(original));
        Assert.False(File.Exists(applied.DestinationPath));
    }

    [Fact]
    public async Task Undo_refuses_to_overwrite_a_recreated_source()
    {
        var original = Write("report.txt", "old");
        var engine = Engine();
        var applied = Assert.IsType<JournalEntry>(await engine.ProcessAsync(original, [Rule()], false));
        Assert.Equal(LogKind.Applied, applied.Kind);
        Write("report.txt", "new");
        Assert.NotEqual(LogKind.Undone, (await engine.UndoAsync())?.Kind);
        Assert.Equal("new", File.ReadAllText(original));
        Assert.Equal("old", File.ReadAllText(applied.DestinationPath!));
    }

    [Fact]
    public async Task Undo_never_deletes_an_edited_copy()
    {
        var original = Write("report.txt", "old");
        var engine = Engine();
        var applied = Assert.IsType<JournalEntry>(await engine.ProcessAsync(original, [Rule(RuleAction.Copy)], false));
        Assert.Equal(LogKind.Applied, applied.Kind);
        File.WriteAllText(applied.DestinationPath!, "updated");
        Assert.NotEqual(LogKind.Undone, (await engine.UndoAsync())?.Kind);
        Assert.Equal("old", File.ReadAllText(original));
        Assert.Equal("updated", File.ReadAllText(applied.DestinationPath!));
    }

    [Fact]
    public async Task Search_reads_actual_txt_docx_pdf_and_respects_type_filter()
    {
        var txt = Write("report.txt", "Before the needle after.");
        var docx = Path.Combine(root, "report.docx");
        using (var zip = ZipFile.Open(docx, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
        {
            writer.Write("""<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Office needle context</w:t></w:r></w:p></w:body></w:document>""");
        }
        var pdf = Path.Combine(root, "report.pdf");
        File.WriteAllBytes(pdf, CreatePdf());
        Write("ignored.bin", "needle");
        var search = new DocumentSearchService();
        var hits = await search.SearchAsync(root, "NEEDLE");
        Assert.Equal(3, hits.Count);
        foreach (var path in new[] { txt, docx, pdf })
        {
            var hit = Assert.Single(hits, h => h.FilePath == path);
            Assert.Contains("needle", hit.Snippet, StringComparison.OrdinalIgnoreCase);
        }
        var onlyPdf = Assert.Single(await search.SearchAsync(root, "needle", [".pdf"]));
        Assert.Equal(pdf, onlyPdf.FilePath);
        Assert.Contains("Printed", onlyPdf.Snippet);
    }

    private static byte[] CreatePdf()
    {
        const string page = "BT /F1 14 Tf 50 700 Td (Printed needle context) Tj ET\n";
        var objects = new[] {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {page.Length} >>\nstream\n{page}endstream"
        };
        using var buffer = new MemoryStream();
        void Append(string s) => buffer.Write(Encoding.ASCII.GetBytes(s));
        Append("%PDF-1.4\n");
        var offsets = new List<long>();
        foreach (var obj in objects)
        {
            offsets.Add(buffer.Position);
            Append($"{offsets.Count} 0 obj\n{obj}\nendobj\n");
        }
        var start = buffer.Position;
        Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Append(offset.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
        Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        return buffer.ToArray();
    }

    [Fact]
    public async Task Config_missing_or_malformed_recovers_to_safe_defaults()
    {
        var path = Path.Combine(root, "config.json");
        var store = new ConfigStore(path);
        var missing = await store.LoadAsync();
        Assert.True(missing.Config.DryRun);
        Assert.Empty(missing.Config.WatchedDirectories);
        Write("config.json", "{ broken");
        var broken = await store.LoadAsync();
        Assert.True(broken.Config.DryRun);
        Assert.Empty(broken.Config.WatchedDirectories);
        Assert.False(string.IsNullOrWhiteSpace(broken.Warning));
    }

    [Fact]
    public async Task Config_round_trips_rule_and_search_settings()
    {
        var path = Path.Combine(root, "cfg", "config.json");
        var config = new AppConfig
        {
            WatchedDirectories = [root], Rules = [Rule() with { NamePattern = "invoice-*" }],
            DryRun = false, SearchDirectory = root, SearchExtensions = [".pdf"]
        };
        await new ConfigStore(path).SaveAsync(config);
        var read = await new ConfigStore(path).LoadAsync();
        Assert.False(read.Config.DryRun);
        Assert.Equal(config.WatchedDirectories, read.Config.WatchedDirectories);
        Assert.Equal(config.SearchDirectory, read.Config.SearchDirectory);
        Assert.Equal(config.SearchExtensions, read.Config.SearchExtensions);
        var savedRule = Assert.Single(read.Config.Rules);
        Assert.Equal(config.Rules[0].Id, savedRule.Id);
        Assert.Equal("invoice-*", savedRule.NamePattern);
    }
}
