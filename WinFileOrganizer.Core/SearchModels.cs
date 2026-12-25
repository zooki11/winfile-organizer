namespace WinFileOrganizer.Core;

public sealed record AppConfig
{
    public string[] WatchedDirectories { get; init; } = [];
    public SortRule[] Rules { get; init; } = [];
    public bool DryRun { get; init; } = true;
    public string? SearchDirectory { get; init; }
    public string[] SearchExtensions { get; init; } = [];
}

public sealed record ConfigReadResult(AppConfig Config, string? Warning);
public sealed record SearchHit(string FilePath, string Extension, string Snippet);
