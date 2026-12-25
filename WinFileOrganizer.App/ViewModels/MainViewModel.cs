using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Windows.Threading;
using WinFileOrganizer.Core;
using Wpf = System.Windows;

namespace WinFileOrganizer.App.ViewModels;

public sealed class MainViewModel : Bindable, IDisposable
{
    private readonly ConfigStore store;
    private readonly RuleEngine engine;
    private readonly DocumentSearchService search;
    private readonly FolderWatcherService watcher;
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly SemaphoreSlim operations = new(1,1);
    private readonly SemaphoreSlim saves = new(1,1);
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? searchRequest;
    private SortRule[] activeRules = [];
    private bool ready, disposed, busy;
    private volatile bool dryRun = true;
    private int selectedTab;
    private string statusMessage = "Слежение на паузе";
    private string searchDirectory = "", searchQuery = "", searchExtensionsText = "";
    private string searchStatus = "Выберите папку и введите запрос.";
    private string? selectedDirectory;
    private SortRule? selectedRule;
    private SearchHit? selectedHit;
    private RuleDraft draft = new();
    private bool editing;

    public ObservableCollection<string> WatchedDirectories { get; } = [];
    public ObservableCollection<SortRule> Rules { get; } = [];
    public ObservableCollection<JournalEntry> Journal { get; } = [];
    public ObservableCollection<SearchHit> SearchResults { get; } = [];
    public RuleAction[] RuleActions { get; } = Enum.GetValues<RuleAction>();
    public NameMatchMode[] NameMatchModes { get; } = Enum.GetValues<NameMatchMode>();

    public int SelectedTab {get => selectedTab; set => Set(ref selectedTab,value);}
    public string StatusMessage {get => statusMessage; private set => Set(ref statusMessage,value);}
    public bool IsWatching => watcher.IsRunning;
    public bool IsBusy {get => busy; private set => Set(ref busy,value);}
    public bool DryRun
    {
        get => dryRun;
        set
        {
            if (value == dryRun) return;
            if (!value && IsWatching && !Confirm("Разрешить фоновое изменение файлов?"))
            {
                dispatcher.BeginInvoke(new Action(() => Changed(nameof(DryRun))));
                return;
            }
            dryRun=value;
            Changed();
            RequestSave();
        }
    }
    public string? SelectedDirectory {get => selectedDirectory; set => Set(ref selectedDirectory,value);}
    public SortRule? SelectedRule {get => selectedRule; set => Set(ref selectedRule,value);}
    public SearchHit? SelectedHit {get => selectedHit; set => Set(ref selectedHit,value);}
    public RuleDraft Draft {get => draft; private set => Set(ref draft,value);}
    public bool IsEditingRule {get => editing; private set => Set(ref editing,value);}
    public string SearchStatus {get => searchStatus; private set => Set(ref searchStatus,value);}
    public string SearchDirectory {get => searchDirectory; set {if(Set(ref searchDirectory,value ?? "")){RequestSave();QueueSearch();}}}
    public string SearchQuery {get => searchQuery; set {if(Set(ref searchQuery,value ?? "")) QueueSearch();}}
    public string SearchExtensionsText {get => searchExtensionsText; set {if(Set(ref searchExtensionsText,value ?? "")){RequestSave();QueueSearch();}}}

    public ICommand StartCommand {get;}
    public ICommand PauseCommand {get;}
    public ICommand RunNowCommand {get;}
    public ICommand UndoCommand {get;}
    public ICommand AddDirectoryCommand {get;}
    public ICommand RemoveDirectoryCommand {get;}
    public ICommand AddRuleCommand {get;}
    public ICommand EditRuleCommand {get;}
    public ICommand DeleteRuleCommand {get;}
    public ICommand ToggleRuleCommand {get;}
    public ICommand PresetsCommand {get;}
    public ICommand SaveRuleCommand {get;}
    public ICommand CancelRuleCommand {get;}
    public ICommand ChooseSearchDirectoryCommand {get;}
    public ICommand OpenResultCommand {get;}
    public ICommand OpenResultDirectoryCommand {get;}

    public MainViewModel(ConfigStore store, RuleEngine engine, DocumentSearchService search)
    {
        this.store=store; this.engine=engine; this.search=search;
        watcher=new FolderWatcherService(ProcessWatchedAsync);
        watcher.Warning += OnWarning;
        engine.EntryAdded += OnEntry;
        StartCommand=Command(Start,()=>ready && !IsWatching && WatchedDirectories.Count>0 && Rules.Any(x=>x.IsEnabled));
        PauseCommand=Command(Pause,()=>IsWatching);
        RunNowCommand=Command(RunNowAsync,()=>ready && !IsBusy && WatchedDirectories.Count>0 && Rules.Any(x=>x.IsEnabled));
        UndoCommand=Command(UndoAsync,()=>ready && !IsBusy && engine.CanUndo);
        AddDirectoryCommand=Command(AddDirectory,()=>ready && !IsWatching && !IsBusy);
        RemoveDirectoryCommand=Command(RemoveDirectory,()=>ready && !IsWatching && !IsBusy && SelectedDirectory is not null);
        AddRuleCommand=Command(()=>BeginEdit(null),()=>ready && !IsEditingRule);
        EditRuleCommand=Command(()=>BeginEdit(SelectedRule),()=>ready && SelectedRule is not null && !IsEditingRule);
        DeleteRuleCommand=Command(DeleteRule,()=>ready && SelectedRule is not null && !IsEditingRule);
        ToggleRuleCommand=Command(ToggleRule,()=>ready && SelectedRule is not null && !IsEditingRule);
        PresetsCommand=Command(LoadPresets,()=>ready && !IsEditingRule);
        SaveRuleCommand=Command(SaveRule,()=>IsEditingRule);
        CancelRuleCommand=Command(()=>IsEditingRule=false,()=>IsEditingRule);
        ChooseSearchDirectoryCommand=Command(()=>{var path=PickFolder();if(path is not null) SearchDirectory=path;},()=>ready);
        OpenResultCommand=Command(()=>OpenHit(false),()=>SelectedHit is not null);
        OpenResultDirectoryCommand=Command(()=>OpenHit(true),()=>SelectedHit is not null);
    }

    private UiCommand Command(Action work, Func<bool>? allowed=null) =>
        new(()=>{work();return Task.CompletedTask;},allowed,ShowError);
    private UiCommand Command(Func<Task> work, Func<bool>? allowed=null) => new(work,allowed,ShowError);
    private void ShowError(Exception ex) => StatusMessage = "Ошибка: " + ex.Message;
    private static bool Confirm(string message) => Wpf.MessageBox.Show(message,"WinFileOrganizer",Wpf.MessageBoxButton.YesNo,
        Wpf.MessageBoxImage.Warning,Wpf.MessageBoxResult.No)==Wpf.MessageBoxResult.Yes;
    private static string? PickFolder()
    {
        var dialog=new Microsoft.Win32.OpenFolderDialog { Title="Выберите папку", Multiselect=false };
        return dialog.ShowDialog()==true ? dialog.FolderName : null;
    }

    public async Task InitializeAsync()
    {
        if (ready) return;
        var loaded=await store.LoadAsync(lifetime.Token);
        foreach(var path in loaded.Config.WatchedDirectories.Distinct(StringComparer.OrdinalIgnoreCase)) WatchedDirectories.Add(path);
        foreach(var rule in loaded.Config.Rules) Rules.Add(rule);
        foreach(var entry in engine.Journal.Take(500)) Journal.Add(entry);
        // Safety interlock: after a restart the user must explicitly re-arm live sorting.
        DryRun=true;
        SearchDirectory=loaded.Config.SearchDirectory ?? "";
        SearchExtensionsText=string.Join(", ",loaded.Config.SearchExtensions);
        Volatile.Write(ref activeRules,Rules.ToArray());
        StatusMessage=loaded.Warning ?? "Слежение на паузе. Включён Dry-Run.";
        ready=true;
        QueueSearch();
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnWarning(string warning)
    {
        if (!disposed) dispatcher.BeginInvoke(new Action(() => StatusMessage=warning));
    }

    private void OnEntry(JournalEntry entry)
    {
        if (!disposed) dispatcher.BeginInvoke(new Action(() =>
        {
            if (disposed || Journal.Any(x=>x.Id==entry.Id && x.Kind==entry.Kind)) return;
            Journal.Insert(0,entry);
            while(Journal.Count>500) Journal.RemoveAt(Journal.Count-1);
            StatusMessage=entry.Title;
            CommandManager.InvalidateRequerySuggested();
        }));
    }

    private async void RequestSave()
    {
        if (!ready || disposed) return;
        var config=new AppConfig
        {
            WatchedDirectories=WatchedDirectories.ToArray(), Rules=Rules.ToArray(), DryRun=DryRun,
            SearchDirectory=string.IsNullOrWhiteSpace(SearchDirectory)?null:SearchDirectory.Trim(),
            SearchExtensions=SplitExtensions(SearchExtensionsText)
        };
        try
        {
            await saves.WaitAsync(lifetime.Token);
            try { await store.SaveAsync(config,lifetime.Token); }
            finally { saves.Release(); }
        }
        catch(OperationCanceledException) { }
        catch(Exception ex) { if(!disposed) ShowError(ex); }
    }

    private void Start()
    {
        if (!DryRun && !Confirm("Запустить фоновую сортировку с изменением файлов в выбранных папках?")) return;
        watcher.Start(WatchedDirectories.ToArray());
        Changed(nameof(IsWatching));
        StatusMessage=IsWatching ? (DryRun?"Слежение включено в режиме Dry-Run.":"Слежение включено.") : "Нет доступных папок для слежения.";
    }

    private void Pause()
    {
        watcher.Stop();
        Changed(nameof(IsWatching));
        StatusMessage="Слежение на паузе.";
    }

    private void AddDirectory()
    {
        var path=PickFolder();
        if (path is null) return;
        var match=WatchedDirectories.FirstOrDefault(x=>string.Equals(x,path,StringComparison.OrdinalIgnoreCase));
        if(match is not null){SelectedDirectory=match;return;}
        WatchedDirectories.Add(path);
        SelectedDirectory=path;
        RequestSave();
        CommandManager.InvalidateRequerySuggested();
    }

    private void RemoveDirectory()
    {
        if(SelectedDirectory is { } path) WatchedDirectories.Remove(path);
        SelectedDirectory=null;
        RequestSave();
    }

    private async Task ProcessWatchedAsync(string path,CancellationToken token)
    {
        await operations.WaitAsync(token).ConfigureAwait(false);
        try { await ProcessOneAsync(path,Volatile.Read(ref activeRules),DryRun,token).ConfigureAwait(false); }
        finally { operations.Release(); }
    }

    private async Task<bool> ProcessOneAsync(string file,SortRule[] snapshot,bool preview,CancellationToken token,ISet<string>? reservations=null)
    {
        var plan=engine.PlanFile(file,snapshot,reservations);
        if(plan is null) return false;
        if(!preview) watcher.Suppress(plan.DestinationPath);
        var result=await engine.ApplyAsync(plan,preview,token).ConfigureAwait(false);
        if(result.Kind==LogKind.Applied && result.DestinationPath is { } destination) watcher.Suppress(destination);
        if(result.Kind==LogKind.Planned && result.DestinationPath is { } previewPath) reservations?.Add(previewPath);
        return result.Kind is LogKind.Applied or LogKind.Planned;
    }

    private async Task RunNowAsync()
    {
        var preview=DryRun;
        if(!preview && !Confirm("Применить правила к файлам в выбранных папках?")) return;
        IsBusy=true;
        var paths=WatchedDirectories.ToArray();
        var snapshot=Volatile.Read(ref activeRules);
        var token=lifetime.Token;
        try
        {
            var count=await Task.Run(async () =>
            {
                await operations.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var n=0;
                    var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var folder in paths)
                    {
                        token.ThrowIfCancellationRequested();
                        if(!Directory.Exists(folder)) { OnWarning("Папка недоступна: "+folder);continue; }
                        try
                        {
                            foreach(var file in Directory.GetFiles(folder))
                                if(!IsTemporary(file)) files.Add(file);
                        }
                        catch(IOException ex) {OnWarning(ex.Message);}
                        catch(UnauthorizedAccessException ex) {OnWarning(ex.Message);}
                    }
                    var reservations=preview ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
                    foreach(var file in files.Order(StringComparer.OrdinalIgnoreCase))
                    {
                        token.ThrowIfCancellationRequested();
                        try { if(await ProcessOneAsync(file,snapshot,preview,token,reservations).ConfigureAwait(false)) n++; }
                        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                        { OnWarning(ex.Message); }
                    }
                    return n;
                }
                finally{operations.Release();}
            },token);
            StatusMessage=preview?$"Dry-Run: операций в плане — {count}.":$"Выполнено операций: {count}.";
        }
        finally { IsBusy=false; }
    }

    private static bool IsTemporary(string path) => new[] {".tmp",".part",".crdownload",".download",".partial"}
        .Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);

    private async Task UndoAsync()
    {
        IsBusy=true;
        var resume=IsWatching;
        if(resume) Pause();
        var token=lifetime.Token;
        try
        {
            await operations.WaitAsync(token);
            try
            {
                var result=await engine.UndoAsync(token);
                StatusMessage=result?.Title ?? "Нет операций для отката.";
            }
            finally { operations.Release(); }
        }
        finally
        {
            try
            {
                if(resume && !disposed) {watcher.Start(WatchedDirectories.ToArray()); Changed(nameof(IsWatching));}
            }
            finally { IsBusy=false; }
        }
    }

    private void BeginEdit(SortRule? rule)
    {
        Draft=rule is null ? new RuleDraft() : RuleDraft.From(rule);
        IsEditingRule=true;
    }

    private void RulesChanged()
    {
        Volatile.Write(ref activeRules,Rules.ToArray());
        RequestSave();
        CommandManager.InvalidateRequerySuggested();
    }

    private void DeleteRule()
    {
        if(SelectedRule is not { } item) return;
        Rules.Remove(item);
        SelectedRule=null;
        RulesChanged();
    }

    private void ToggleRule()
    {
        if(SelectedRule is not { } item) return;
        var updated=item with {IsEnabled=!item.IsEnabled};
        Rules[Rules.IndexOf(item)]=updated;
        SelectedRule=updated;
        RulesChanged();
    }

    private void LoadPresets()
    {
        var existing=Rules.Select(x=>x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added=0;
        var insertAt=0;
        foreach(var preset in RulePresets.Create())
            if(existing.Add(preset.Name)){Rules.Insert(insertAt++,preset); added++;}
        RulesChanged();
        StatusMessage=added==0?"Все пресеты уже добавлены.":$"Добавлено пресетов: {added}.";
    }

    private void SaveRule()
    {
        var name=Draft.Name?.Trim() ?? "";
        if(name.Length==0) throw new ArgumentException("Введите название правила.");
        if(Rules.Any(x=>x.Id!=Draft.Id && string.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Правило с таким названием уже есть.");
        var pattern=string.IsNullOrWhiteSpace(Draft.NamePattern)?null:Draft.NamePattern.Trim();
        if(pattern is not null && Draft.NameMatchMode==NameMatchMode.Regex) _=new Regex(pattern,RegexOptions.None,TimeSpan.FromMilliseconds(150));
        var min=ReadSize(Draft.MinBytes); var max=ReadSize(Draft.MaxBytes);
        if(min>max) throw new ArgumentException("Минимальный размер больше максимального.");
        var from=ReadDate(Draft.ModifiedFromUtc,false); var to=ReadDate(Draft.ModifiedToUtc,true);
        if(from>to) throw new ArgumentException("Начальная дата позже конечной.");
        var template=Draft.PathTemplate?.Trim() ?? "";
        if(template.Length==0) throw new ArgumentException("Введите шаблон имени файла.");
        if(Draft.Action==RuleAction.Rename && template.IndexOfAny(['/','\\'])>=0)
            throw new ArgumentException("Переименование не меняет папку. Для этого используйте перенос.");
        var rule=new SortRule
        {
            Id=Draft.Id==Guid.Empty?Guid.NewGuid():Draft.Id, Name=name, IsEnabled=Draft.IsEnabled,
            Extensions=SplitExtensions(Draft.ExtensionsText), NamePattern=pattern, NameMatchMode=Draft.NameMatchMode,
            MinBytes=min,MaxBytes=max,ModifiedFromUtc=from,ModifiedToUtc=to,Action=Draft.Action,
            DestinationDirectory=Draft.DestinationDirectory?.Trim() ?? "",PathTemplate=template
        };
        var current=Rules.FirstOrDefault(x=>x.Id==rule.Id);
        if(current is null) Rules.Add(rule); else Rules[Rules.IndexOf(current)]=rule;
        SelectedRule=rule;
        IsEditingRule=false;
        RulesChanged();
        StatusMessage="Правило сохранено.";
    }

    private static long? ReadSize(string? value) => string.IsNullOrWhiteSpace(value) ? null :
        long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var number) && number>=0 ? number :
        throw new ArgumentException("Размер задаётся целым числом байт.");
    private static DateTimeOffset? ReadDate(string? value,bool endOfDay)
    {
        if(string.IsNullOrWhiteSpace(value)) return null;
        if(!DateOnly.TryParseExact(value.Trim(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
            throw new ArgumentException("Введите дату в формате ГГГГ-ММ-ДД.");
        return new DateTimeOffset(date.ToDateTime(endOfDay?TimeOnly.MaxValue:TimeOnly.MinValue),TimeSpan.Zero);
    }
    private static string[] SplitExtensions(string? value) => (value ?? "").Split([',',';',' ','\t','\n'],
        StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
        .Select(x=>"."+x.TrimStart('*','.').ToLowerInvariant()).Where(x=>x.Length>1).Distinct().ToArray();

    private async void QueueSearch()
    {
        searchRequest?.Cancel();
        if(!ready || disposed) return;
        var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        searchRequest=request;
        var token=request.Token;
        var root=SearchDirectory.Trim(); var query=SearchQuery.Trim();
        SearchResults.Clear(); SelectedHit=null;
        try
        {
            if(query.Length==0 || root.Length==0){SearchStatus="Выберите папку и введите запрос.";return;}
            if(!Directory.Exists(root)){SearchStatus="Папка поиска недоступна.";return;}
            var extensions=SplitExtensions(SearchExtensionsText);
            SearchStatus="Поиск…";
            await Task.Delay(220,token);
            var results=await Task.Run(()=>search.SearchAsync(root,query,extensions.Length==0?null:extensions,token),token);
            token.ThrowIfCancellationRequested();
            foreach(var hit in results) SearchResults.Add(hit);
            SearchStatus=results.Count==0?"Ничего не найдено.":$"Найдено: {results.Count}.";
        }
        catch(OperationCanceledException) { }
        catch(Exception ex){if(!token.IsCancellationRequested) SearchStatus="Не удалось выполнить поиск: "+ex.Message;}
        finally
        {
            if(ReferenceEquals(request,searchRequest)) searchRequest=null;
            request.Dispose();
        }
    }

    private void OpenHit(bool folder)
    {
        if(SelectedHit is not { } hit) return;
        if(folder)
        {
            var parent=Path.GetDirectoryName(hit.FilePath);
            if(parent is null || !Directory.Exists(parent)) throw new DirectoryNotFoundException("Папка результата недоступна.");
            Process.Start(new ProcessStartInfo(parent){UseShellExecute=true});
        }
        else
        {
            if(!File.Exists(hit.FilePath)) throw new FileNotFoundException("Результат больше не существует.");
            Process.Start(new ProcessStartInfo(hit.FilePath){UseShellExecute=true});
        }
    }

    public void Dispose()
    {
        if(disposed) return;
        disposed=true;
        engine.EntryAdded-=OnEntry;
        watcher.Warning-=OnWarning;
        lifetime.Cancel();
        watcher.Dispose();
    }
}
