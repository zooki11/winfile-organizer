namespace WinFileOrganizer.Core;

public sealed class FolderWatcherService(Func<string,CancellationToken,Task> process) : IDisposable
{
    private static readonly StringComparer Comparer=OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;
    private readonly Dictionary<string,CancellationTokenSource> _pending=new(Comparer);
    private readonly Dictionary<string,DateTimeOffset> _suppressed=new(Comparer);
    private readonly List<FileSystemWatcher> _watchers=[];
    private readonly object _sync=new();
    private bool _disposed;
    public event Action<string>? Warning;
    public bool IsRunning { get { lock(_sync)return _watchers.Count>0; } }
    private void Warn(string message) { try { Warning?.Invoke(message); } catch { } }
    public void Start(IEnumerable<string> directories)
    {
        lock(_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed,this);
            Stop();
            foreach(var dir in directories.Where(d=>!string.IsNullOrWhiteSpace(d)).Distinct(Comparer))
            {
                FileSystemWatcher? watch=null;
                try
                {
                    if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                        throw new IOException("Слежение за ссылками не поддерживается.");
                    watch=new(Path.GetFullPath(dir)) { NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size, IncludeSubdirectories=false };
                    watch.Created+=Changed;watch.Changed+=Changed;watch.Renamed+=Renamed;
                    watch.Error+=(_,e)=>Warn("Слежение: "+e.GetException().Message+" Проверьте папку вручную.");
                    _watchers.Add(watch);watch.EnableRaisingEvents=true;
                }
                catch(Exception e) when(e is IOException or ArgumentException or UnauthorizedAccessException)
                {
                    if(watch is not null){_watchers.Remove(watch);watch.Dispose();}
                    Warn(dir+": "+e.Message);
                }
            }
        }
    }
    private void Changed(object sender,FileSystemEventArgs e)=>Queue(sender,e.FullPath);
    private void Renamed(object sender,RenamedEventArgs e)=>Queue(sender,e.FullPath);
    private static bool IsTemporary(string path)
    {
        var name=Path.GetFileName(path);
        return name.StartsWith(".")||name.StartsWith("~$")||Path.GetExtension(name).ToLowerInvariant() is
            ".tmp" or ".part" or ".crdownload" or ".download" or ".partial" or ".opdownload";
    }
    public void Suppress(string path)
    {
        if(string.IsNullOrWhiteSpace(path))return;
        path=Path.GetFullPath(path);
        lock(_sync)
        {
            var now=DateTimeOffset.UtcNow;
            foreach(var k in _suppressed.Where(x=>x.Value<=now).Select(x=>x.Key).ToArray())_suppressed.Remove(k);
            _suppressed[path]=now.AddSeconds(8);
            if(_pending.Remove(path,out var old))old.Cancel();
        }
    }
    private void Queue(object sender,string path)
    {
        if(IsTemporary(path))return;
        lock(_sync)
        {
            if(_disposed||sender is not FileSystemWatcher watch||!_watchers.Contains(watch))return;
            if(_suppressed.TryGetValue(path,out var until))
            { if(until>DateTimeOffset.UtcNow)return; _suppressed.Remove(path); }
            if(_pending.Remove(path,out var old))old.Cancel();
            var cts=new CancellationTokenSource();
            _pending[path]=cts;
            _=Task.Run(()=>HandleAsync(path,cts));
        }
    }
    private static (long Length,DateTime Write)? Observe(string path)
    {
        var f=new FileInfo(path);
        if(!f.Exists||(f.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)return null;
        return (f.Length,f.LastWriteTimeUtc);
    }
    private async Task HandleAsync(string path,CancellationTokenSource cts)
    {
        var ct=cts.Token;
        try
        {
            await Task.Delay(420,ct).ConfigureAwait(false);
            for(int attempt=0;;attempt++)
            {
                try
                {
                    var before=Observe(path);
                    if(before is null)return;
                    await Task.Delay(400,ct).ConfigureAwait(false);
                    var after=Observe(path);
                    if(after is null)return;
                    if(before!=after)throw new IOException("Файл ещё изменяется.");
                    using(var probe=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None)) { }
                    ct.ThrowIfCancellationRequested();
                    lock(_sync)
                    {
                        if(!_pending.TryGetValue(path,out var current)||current!=cts)return;
                    }
                    await process(path,ct).ConfigureAwait(false);
                    return;
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                {
                    if(attempt>=6){Warn($"{path}: файл не готов или заблокирован ({e.Message})");return;}
                    await Task.Delay(Math.Min(4000,300<<attempt),ct).ConfigureAwait(false);
                }
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
        catch(Exception e){ Warn($"{path}: {e.Message}"); }
        finally
        {
            lock(_sync)
            {
                if(_pending.TryGetValue(path,out var current)&&current==cts)_pending.Remove(path);
                cts.Dispose();
            }
        }
    }
    public void Stop()
    {
        lock(_sync)
        {
            foreach(var w in _watchers)w.Dispose();
            _watchers.Clear();
            foreach(var c in _pending.Values)c.Cancel();
            _pending.Clear();_suppressed.Clear();
        }
    }
    public void Dispose()
    {
        lock(_sync){ if(_disposed)return;_disposed=true;Stop(); }
    }
}
