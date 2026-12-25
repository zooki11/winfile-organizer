using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using WinFileOrganizer.Core;

namespace WinFileOrganizer.App;
internal sealed class DemoFixtures : IDisposable
{
    private readonly string root;
    public DemoFixtures(string? basePath = null)
    {
        if (basePath is not null && !Path.IsPathFullyQualified(basePath))
            throw new ArgumentException("Для демопапки нужен абсолютный путь.");
        var parent = Path.GetFullPath(basePath ?? Path.GetTempPath());
        root = Path.Combine(parent, "WinFileOrganizer-Demo-"+Guid.NewGuid().ToString("N")[..8]);
        if (Directory.Exists(root) || File.Exists(root))
            throw new IOException("Изолированная демопапка уже существует.");
        Directory.CreateDirectory(root);
    }
    public string Root => root;
    public string ConfigPath => Path.Combine(root,"config.json");
    public string JournalPath => Path.Combine(root,"journal.json");
    public async Task SeedAsync(ConfigStore config,RuleEngine engine)
    {
        var inbox=Directory.CreateDirectory(Path.Combine(root,"Входящие")).FullName;
        var library=Directory.CreateDirectory(Path.Combine(root,"Документы")).FullName;
        var names=new[] { "Акт_выполненных_работ.md","Счёт_на_оплату.txt","Отчёт_по_проекту.txt","Материалы_презентации.zip","Интерфейс_эскиз.png" };
        foreach(var name in names) File.WriteAllText(Path.Combine(inbox,name),"Синтетический файл для демонстрации WinFileOrganizer.");
        File.WriteAllText(Path.Combine(library,"Бриф_на_интерфейс.md"),"Дизайн интерфейса WinFileOrganizer. На согласование передаём три макета и прототип окна поиска.");
        File.WriteAllText(Path.Combine(library,"План_тестирования.txt"),"В согласование вошли сценарии предпросмотра, восстановления файла и поиска в документах.");
        File.WriteAllText(Path.Combine(library,"Заметки_по_проекту.csv"),"этап,описание\nпроверка,согласование правил сортировки WinFileOrganizer и проверка архива");
        MakeDocx(Path.Combine(library, "Техническое_задание.docx"));
        MakePdf(Path.Combine(library, "WinFileOrganizer_review.pdf"));
        var rules=RulePresets.Create().ToArray();
        await config.SaveAsync(new AppConfig{DryRun=true,WatchedDirectories=[inbox],SearchDirectory=library,Rules=rules});
        foreach(var name in names) await engine.ProcessAsync(Path.Combine(inbox,name),rules,true);
    }
    private static void MakeDocx(string path)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        void Put(string name, string text)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(text);
        }
        Put("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
        Put("_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
        Put("word/document.xml", """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>WinFileOrganizer. Согласовать быстрый поиск в файлах и предпросмотр маршрутов перед сортировкой.</w:t></w:r></w:p></w:body></w:document>""");
    }
    private static void MakePdf(string path)
    {
        const string page = "BT /F1 14 Tf 50 700 Td (WinFileOrganizer review: verify the rules and approve the demo.) Tj ET\n";
        var objects = new[] {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {page.Length} >>\nstream\n{page}endstream"
        };
        using var stream = File.Open(path, FileMode.CreateNew);
        void Write(string text) => stream.Write(Encoding.ASCII.GetBytes(text));
        Write("%PDF-1.4\n");
        var offsets = new List<long>();
        foreach (var obj in objects)
        {
            offsets.Add(stream.Position);
            Write($"{offsets.Count} 0 obj\n{obj}\nendobj\n");
        }
        var xref = stream.Position;
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write(offset.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
    public void Dispose()
    {
        try { if(Directory.Exists(root)) Directory.Delete(root,true); }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }
}