namespace WinFileOrganizer.Core;
public enum RuleAction { Move, Copy, Rename }
public enum NameMatchMode { Glob, Regex }
public sealed record SortRule
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "Новое правило";
    public bool IsEnabled { get; init; } = true;
    public string[] Extensions { get; init; } = [];
    public string? NamePattern { get; init; }
    public NameMatchMode NameMatchMode { get; init; }
    public long? MinBytes { get; init; }
    public long? MaxBytes { get; init; }
    public DateTimeOffset? ModifiedFromUtc { get; init; }
    public DateTimeOffset? ModifiedToUtc { get; init; }
    public RuleAction Action { get; init; }
    public string DestinationDirectory { get; init; } = "";
    public string PathTemplate { get; init; } = "{name}";
}
public sealed record SortPlan(string SourcePath,string DestinationPath,RuleAction Action,string RuleName);
public enum LogKind { Planned, Applied, Undone, Failed, Skipped, Info }
public sealed record JournalEntry(Guid Id,DateTimeOffset Timestamp,LogKind Kind,RuleAction? Action,string SourcePath,string? DestinationPath,string Title,string Message);
