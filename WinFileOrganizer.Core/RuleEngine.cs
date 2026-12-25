using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
namespace WinFileOrganizer.Core;

public sealed class RuleEngine
{
    private sealed record Entry(JournalEntry Log,string? Hash=null,bool Undone=false);
    private readonly string _path;
    private readonly SemaphoreSlim _gate=new(1,1);
    private readonly object _state=new();
    private List<Entry> _entries=[];
    public event Action<JournalEntry>? EntryAdded;
    public RuleEngine(string? journalPath=null)
    {
        _path=Path.GetFullPath(journalPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"WinFileOrganizer","journal.json"));
        try { if(File.Exists(_path)) _entries=JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_path))?.Where(e=>e?.Log is not null).ToList() ?? []; }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException)
        { _entries.Add(new(new(Guid.NewGuid(),DateTimeOffset.UtcNow,LogKind.Info,null,"",null,"Журнал не загружен",e.Message))); }
    }
    public IReadOnlyList<JournalEntry> Journal { get { lock(_state) return _entries.Select(e=>e.Log).Reverse().ToArray(); } }
    public bool CanUndo { get { lock(_state) return _entries.Any(e=>!e.Undone&&e.Hash!=null&&e.Log.Kind==LogKind.Applied); } }

    public static bool Matches(FileInfo file,SortRule rule)
    {
        if(!rule.IsEnabled||!file.Exists) return false;
        var exts=rule.Extensions??[];
        if(exts.Length>0&&!exts.Any(e=>e is not null&&(e.Trim()=="*"||e.Trim().TrimStart('*','.').Equals(file.Extension.TrimStart('.'),StringComparison.OrdinalIgnoreCase))))return false;
        if(rule.MinBytes is long lo&&file.Length<lo||rule.MaxBytes is long hi&&file.Length>hi)return false;
        var modified=new DateTimeOffset(file.LastWriteTimeUtc);
        if(rule.ModifiedFromUtc is DateTimeOffset from && modified<from || rule.ModifiedToUtc is DateTimeOffset to && modified>to)return false;
        if(string.IsNullOrWhiteSpace(rule.NamePattern)) return true;
        try { return rule.NameMatchMode==NameMatchMode.Regex
            ? Regex.IsMatch(file.Name,rule.NamePattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150))
            : FileSystemName.MatchesSimpleExpression(rule.NamePattern,file.Name,ignoreCase:true); }
        catch(Exception e) when(e is ArgumentException or RegexMatchTimeoutException) { return false; }
    }

    private static readonly StringComparison Comparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
    private static void EnsureNoLink(string path)
    {
        for(string? p=path;p!=null;p=Path.GetDirectoryName(p))
            try { if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0) throw new IOException("Символическая ссылка или точка повторной обработки: "+p); }
            catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException) {}
    }
    private static bool Occupied(string p)=>File.Exists(p)||Directory.Exists(p);
    private static string Available(string path, ISet<string>? reserved = null)
    {
        bool Unused(string candidate) => !Occupied(candidate) && !(reserved?.Contains(candidate) ?? false);
        if(Unused(path))return path;
        string folder=Path.GetDirectoryName(path)!, ext=Path.GetExtension(path), stem=Path.GetFileNameWithoutExtension(path);
        for(int i=1;i<=100000;i++)
        {
            string p=Path.Combine(folder,$"{stem} ({i}){ext}");
            if(Unused(p))return p;
        }
        throw new IOException("Не удалось подобрать свободное имя.");
    }
    public SortPlan? PlanFile(string path, IEnumerable<SortRule> rules, ISet<string>? reservations = null)
    {
        var file=new FileInfo(path);
        if(!file.Exists||(file.Attributes&FileAttributes.ReparsePoint)!=0)return null;
        var r=rules.FirstOrDefault(x=>Matches(file,x));
        if(r is null)return null;
        var values=new Dictionary<string,string>(StringComparer.Ordinal)
        {
            ["name"]=file.Name,["stem"]=Path.GetFileNameWithoutExtension(file.Name),["ext"]=file.Extension.TrimStart('.'),
            ["yyyy"]=file.LastWriteTimeUtc.ToString("yyyy",CultureInfo.InvariantCulture),["MM"]=file.LastWriteTimeUtc.ToString("MM",CultureInfo.InvariantCulture),
            ["dd"]=file.LastWriteTimeUtc.ToString("dd",CultureInfo.InvariantCulture)
        };
        var parts=(r.PathTemplate ?? "{name}").Split(['/','\\']).Select(s=>
            Regex.Replace(s,@"\{([a-zA-Z]+)\}",m=>values.TryGetValue(m.Groups[1].Value,out var v)?v:throw new ArgumentException("Неизвестный параметр: "+m.Value))).ToArray();
        if(parts.Any(s=>string.IsNullOrWhiteSpace(s)||s is "." or ".."||s.IndexOfAny(Path.GetInvalidFileNameChars())>=0||s.IndexOfAny(['{','}',':','/','\\'])>=0||s.EndsWith(' ')||s.EndsWith('.')))
            throw new ArgumentException("Недопустимый сегмент шаблона назначения.");
        if (OperatingSystem.IsWindows() && parts.Any(part => Regex.IsMatch(part.Split('.')[0], @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            throw new ArgumentException("Шаблон использует зарезервированное имя Windows.");
        var dir=file.DirectoryName!;
        var configured=r.DestinationDirectory?.Trim()??"";
        var root=r.Action==RuleAction.Rename||configured.Length==0?dir:Path.GetFullPath(configured,dir);
        if(r.Action==RuleAction.Rename&&(parts.Length!=1||(configured.Length>0&&!Path.GetFullPath(configured,dir).Equals(dir,Comparison))))
            throw new ArgumentException("Переименование допускается только в исходной папке.");
        if(configured.Length>0&&!Path.IsPathRooted(configured)&&!root.Equals(dir,Comparison)&&!root.StartsWith(Path.TrimEndingDirectorySeparator(dir)+Path.DirectorySeparatorChar,Comparison))
            throw new ArgumentException("Относительная папка назначения выходит за пределы исходной папки.");
        string dest=Path.GetFullPath(Path.Combine([root,..parts]));
        EnsureNoLink(file.FullName);EnsureNoLink(dest);
        if(dest.Equals(file.FullName,Comparison))return null;
        var available = Available(dest, reservations);
        reservations?.Add(available);
        return new(file.FullName,available,r.Action,r.Name);
    }

    private static Task<string> HashAsync(string p,CancellationToken ct)=>HashFile(p,ct);
    private static async Task<string> HashFile(string p,CancellationToken ct)
    {
        await using var f=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(f,ct).ConfigureAwait(false));
    }
    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string tmp=_path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { JsonSerializer.Serialize(f,_entries);f.Flush(true); }
            File.Move(tmp,_path,true);
        }
        finally { File.Delete(tmp); }
    }
    private JournalEntry Add(LogKind kind,RuleAction? action,string source,string? dest,string title,string message,string? hash=null,Guid? undone=null,bool persist=false)
    {
        var log=new JournalEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,kind,action,source,dest,title,message);
        lock(_state)
        {
            if(undone is Guid id)
            {
                int i=_entries.FindLastIndex(e=>e.Log.Id==id);
                if(i>=0)_entries[i]=_entries[i] with { Undone=true };
            }
            _entries.Add(new(log,hash));
            if(persist)
                try { Save(); } catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                {
                    log=log with { Message=log.Message+" Журнал не сохранён на диск: "+e.Message };
                    _entries[^1]=new(log,hash);
                }
        }
        var handlers=EntryAdded;
        if(handlers is not null)
            foreach(Action<JournalEntry> h in handlers.GetInvocationList()) try { h(log); } catch { }
        return log;
    }
    public async Task<JournalEntry?> ProcessAsync(string path,IEnumerable<SortRule> rules,bool dryRun,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SortPlan? plan;
        try { plan=PlanFile(path,rules); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return Add(LogKind.Failed,null,path,null,"Не удалось составить план",e.Message); }
        return plan is null?null:await ApplyAsync(plan,dryRun,cancellationToken).ConfigureAwait(false);
    }
    public async Task<JournalEntry> ApplyAsync(SortPlan plan,bool dryRun,CancellationToken cancellationToken=default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var source=plan.SourcePath;var dest=plan.DestinationPath;
        try
        {
            source=Path.GetFullPath(source);dest=Path.GetFullPath(dest);
            if(!Enum.IsDefined(plan.Action))throw new ArgumentException("Недопустимое действие.");
            if(source.Equals(dest,Comparison))return Add(LogKind.Skipped,plan.Action,source,dest,plan.RuleName,"Файл уже на месте.");
            if(plan.Action==RuleAction.Rename&&!Path.GetDirectoryName(source)!.Equals(Path.GetDirectoryName(dest),Comparison))
                throw new ArgumentException("Переименование допускается только в исходной папке.");
            EnsureNoLink(source);EnsureNoLink(dest);dest=Available(dest);
            if(!File.Exists(source))throw new FileNotFoundException("Исходный файл не найден.",source);
            if(dryRun)return Add(LogKind.Planned,plan.Action,source,dest,plan.RuleName,"Предпросмотр: файл не изменён.");
            var hash=await HashAsync(source,cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            EnsureNoLink(dest);
            for(int i=0;;i++)
            {
                try
                {
                    if(plan.Action==RuleAction.Copy)
                    {
                        // Publish a finished copy without replacing any existing path.
                        var tmp=Path.Combine(Path.GetDirectoryName(dest)!,".winfile-organizer-"+Guid.NewGuid().ToString("N")+".tmp");
                        try
                        {
                            File.Copy(source,tmp,false);
                            hash=await HashAsync(tmp,cancellationToken).ConfigureAwait(false);
                            cancellationToken.ThrowIfCancellationRequested();
                            File.Move(tmp,dest,false);
                        }
                        finally { File.Delete(tmp); }
                    }
                    else File.Move(source,dest,false);
                    break;
                }
                catch(IOException) when(i<20 && Occupied(dest)) { dest=Available(dest); }
            }
            return Add(LogKind.Applied,plan.Action,source,dest,plan.RuleName,"Операция выполнена.",hash,persist:true);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return Add(LogKind.Failed,plan.Action,source,dest,plan.RuleName,e.Message,persist:!dryRun); }
        finally { _gate.Release(); }
    }
    public async Task<JournalEntry?> UndoAsync(CancellationToken cancellationToken=default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Entry? hit;
            lock(_state)hit=_entries.LastOrDefault(e=>!e.Undone&&e.Hash!=null&&e.Log.Kind==LogKind.Applied);
            if(hit is null)return null;
            var p=hit.Log;var dest=p.DestinationPath!;
            try
            {
                EnsureNoLink(p.SourcePath);EnsureNoLink(dest);
                if(!File.Exists(dest)||await HashAsync(dest,cancellationToken).ConfigureAwait(false)!=hit.Hash)
                    throw new IOException("Файл назначения отсутствует или был изменён. Откат не выполнен.");
                cancellationToken.ThrowIfCancellationRequested();
                if(p.Action==RuleAction.Copy)File.Delete(dest);
                else
                {
                    if(Occupied(p.SourcePath))throw new IOException("Исходный путь занят. Откат не выполнен.");
                    Directory.CreateDirectory(Path.GetDirectoryName(p.SourcePath)!);
                    File.Move(dest,p.SourcePath,false);
                }
                return Add(LogKind.Undone,p.Action,p.SourcePath,dest,p.Title,"Операция отменена.",undone:p.Id,persist:true);
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { return Add(LogKind.Failed,p.Action,p.SourcePath,dest,"Не удалось отменить операцию",e.Message,persist:true); }
        }
        finally { _gate.Release(); }
    }
}
