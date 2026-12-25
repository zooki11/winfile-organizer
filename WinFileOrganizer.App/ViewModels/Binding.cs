using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using WinFileOrganizer.Core;

namespace WinFileOrganizer.App.ViewModels;

public abstract class Bindable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Changed(property);
        CommandManager.InvalidateRequerySuggested();
        return true;
    }
}

internal sealed class UiCommand(Func<Task> execute, Func<bool>? allowed, Action<Exception> onError) : ICommand
{
    private bool running;
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
    public bool CanExecute(object? parameter) => !running && (allowed?.Invoke() ?? true);
    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        running = true;
        CommandManager.InvalidateRequerySuggested();
        try { await execute(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { onError(ex); }
        finally { running = false; CommandManager.InvalidateRequerySuggested(); }
    }
}

public sealed class RuleDraft
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string ExtensionsText { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public string? NamePattern { get; set; }
    public NameMatchMode NameMatchMode { get; set; }
    public string MinBytes { get; set; } = "";
    public string MaxBytes { get; set; } = "";
    public string ModifiedFromUtc { get; set; } = "";
    public string ModifiedToUtc { get; set; } = "";
    public RuleAction Action { get; set; }
    public string DestinationDirectory { get; set; } = "Sorted";
    public string PathTemplate { get; set; } = "{name}";

    public static RuleDraft From(SortRule rule) => new()
    {
        Id = rule.Id, Name = rule.Name, ExtensionsText = string.Join(", ", rule.Extensions),
        IsEnabled = rule.IsEnabled, NamePattern = rule.NamePattern, NameMatchMode = rule.NameMatchMode,
        MinBytes = rule.MinBytes?.ToString() ?? "", MaxBytes = rule.MaxBytes?.ToString() ?? "",
        ModifiedFromUtc = rule.ModifiedFromUtc?.ToString("yyyy-MM-dd") ?? "",
        ModifiedToUtc = rule.ModifiedToUtc?.ToString("yyyy-MM-dd") ?? "",
        Action = rule.Action, DestinationDirectory = rule.DestinationDirectory, PathTemplate = rule.PathTemplate
    };
}
