using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using WinFileOrganizer.App.ViewModels;
using WinFileOrganizer.Core;

namespace WinFileOrganizer.App;
public partial class App : System.Windows.Application
{
    private MainViewModel? vm;
    private DemoFixtures? fixture;
    private Mutex? session;
    private bool ownsSession;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            bool demo = e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
            if (!demo)
            {
                session = new Mutex(false, @"Local\WinFileOrganizer.App");
                try { ownsSession = session.WaitOne(0); }
                catch (AbandonedMutexException) { ownsSession = true; }
                if (!ownsSession)
                {
                    System.Windows.MessageBox.Show("WinFileOrganizer уже запущен. Откройте его из системного трея.", "WinFileOrganizer");
                    Shutdown(); return;
                }
            }
            fixture = demo ? new DemoFixtures(Option(e.Args,"--demo-root=")) : null;
            var config = fixture is null ? new ConfigStore() : new ConfigStore(fixture.ConfigPath);
            var engine = new RuleEngine(fixture?.JournalPath);
            if (fixture is not null) await fixture.SeedAsync(config, engine);
            vm = new MainViewModel(config, engine, new DocumentSearchService());
            await vm.InitializeAsync();
            var tab = Option(e.Args, "--demo-tab=");
            if (demo && tab == "rules")
            {
                vm.SelectedTab = 1;
                vm.SelectedRule = vm.Rules.FirstOrDefault();
                if (vm.EditRuleCommand.CanExecute(null)) vm.EditRuleCommand.Execute(null);
            }
            if (demo && tab == "search") { vm.SelectedTab = 2; vm.SearchQuery = "WinFileOrganizer"; }
            var window = new MainWindow(vm, demo, fixture?.Root, e.Args.Contains("--demo-native", StringComparer.OrdinalIgnoreCase));
            MainWindow = window;
            window.Show();
            var ready = Option(e.Args,"--demo-ready-file=");
            var png = Option(e.Args,"--demo-screenshot=");
            if (demo && (ready is not null || png is not null))
            {
                if (tab == "search") for (int i=0; i<100 && vm.SearchResults.Count==0; i++) await Task.Delay(50);
                if (png is not null)
                {
                    if (!Path.IsPathFullyQualified(png) || !Path.GetExtension(png).Equals(".png", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Для снимка нужен абсолютный путь .png.");
                    var content = (FrameworkElement)window.Content;
                    await window.Dispatcher.InvokeAsync(() =>
                    {
                        content.UpdateLayout();
                        const double ratio = 1.5;
                        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                            (int)Math.Ceiling(content.ActualWidth * ratio),
                            (int)Math.Ceiling(content.ActualHeight * ratio), 96*ratio, 96*ratio,
                            System.Windows.Media.PixelFormats.Pbgra32);
                        bitmap.Render(content);
                        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                        using var stream = File.Open(png,FileMode.CreateNew);
                        encoder.Save(stream);
                    }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                }
                if (ready is not null)
                {
                    using var marker = new StreamWriter(File.Open(ready, FileMode.CreateNew), Encoding.UTF8);
                    marker.WriteLine("WinFileOrganizer demo ready");
                }
            }
            if (demo && e.Args.Contains("--demo-exit", StringComparer.OrdinalIgnoreCase)) Shutdown();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show("Не удалось запустить WinFileOrganizer.\n"+ex.Message, "WinFileOrganizer", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    private static string? Option(string[] args,string prefix) => args.FirstOrDefault(x=>x.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))?[prefix.Length..];
    protected override void OnExit(ExitEventArgs e)
    {
        if (MainWindow is MainWindow shell) shell.Dispose();
        vm?.Dispose();
        fixture?.Dispose();
        if (ownsSession) session?.ReleaseMutex();
        session?.Dispose();
        base.OnExit(e);
    }
}