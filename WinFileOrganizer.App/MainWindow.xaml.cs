using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using WinFileOrganizer.App.ViewModels;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace WinFileOrganizer.App;
public partial class MainWindow : Window, IDisposable
{
    private const int HotKeyId = 0x448F;
    private const int WmHotKey = 0x0312;
    private const uint Modifiers = 0x0002 | 0x0004 | 0x4000;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "WinFileOrganizer";
    private readonly MainViewModel vm;
    private readonly bool demo, nativeIntegration;
    private Forms.NotifyIcon? tray;
    private System.Drawing.Icon? productIcon;
    private Forms.ContextMenuStrip? trayMenu;
    private HwndSource? source;
    private bool hotkey, closing, disposed;
    [DllImport("user32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd,int id);

    public MainWindow(MainViewModel vm, bool demo, string? demoRoot = null, bool nativeDemo = false)
    {
        this.vm = vm; this.demo = demo; nativeIntegration = !demo || nativeDemo;
        InitializeComponent();
        ((DisplayPathConverter)Resources["DisplayPath"]).DemoRoot = demoRoot;
        DataContext = vm;
        try
        {
            if (Environment.ProcessPath is string executable)
                productIcon=System.Drawing.Icon.ExtractAssociatedIcon(executable);
            if(productIcon is not null)
                Icon=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(productIcon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        }
        catch(ArgumentException) { }
        if (demo)
        {
            AutoStart.IsEnabled=false;
            AutoStart.ToolTip="Автозапуск недоступен в деморежиме";
            Title="WinFileOrganizer · демо";
        }
        else
        {
            try { using var key = Registry.CurrentUser.OpenSubKey(RunKey); AutoStart.IsChecked=key?.GetValue(RunValue) is string; }
            catch { AutoStart.IsEnabled=false; AutoStart.ToolTip="Не удалось прочитать параметры автозапуска"; }
        }
        if (nativeIntegration) BuildTray();
    }
    private static void Execute(ICommand command) { if(command.CanExecute(null)) command.Execute(null); }
    private void BuildTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть WinFileOrganizer",null,(_,_)=>Dispatcher.Invoke(()=>ShowFront(false)));
        menu.Items.Add("Поиск по документам",null,(_,_)=>Dispatcher.Invoke(()=>ShowFront(true)));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var start=menu.Items.Add("Старт слежения",null,(_,_)=>Dispatcher.Invoke(()=>Execute(vm.StartCommand)));
        var pause=menu.Items.Add("Пауза",null,(_,_)=>Dispatcher.Invoke(()=>Execute(vm.PauseCommand)));
        var run=menu.Items.Add("Разобрать сейчас",null,(_,_)=>Dispatcher.Invoke(()=>Execute(vm.RunNowCommand)));
        menu.Opening+=(_,_)=>{ start.Enabled=vm.StartCommand.CanExecute(null);pause.Enabled=vm.PauseCommand.CanExecute(null);run.Enabled=vm.RunNowCommand.CanExecute(null); };
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход",null,(_,_)=>Dispatcher.Invoke(()=>{closing=true;System.Windows.Application.Current.Shutdown();}));
        trayMenu=menu;
        tray=new Forms.NotifyIcon{Icon=productIcon??System.Drawing.SystemIcons.Application,Text="WinFileOrganizer",ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=(_,_)=>Dispatcher.Invoke(()=>ShowFront(false));
    }
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if(!nativeIntegration)return;
        var handle=new WindowInteropHelper(this).Handle;
        source=HwndSource.FromHwnd(handle);
        source?.AddHook(WndProc);
        hotkey=RegisterHotKey(handle,HotKeyId,Modifiers,0x46);
        if(!hotkey) AutoStart.ToolTip="Горячая клавиша Ctrl+Shift+F уже занята или недоступна";
    }
    private IntPtr WndProc(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled)
    {
        if(message==WmHotKey && wp.ToInt64()==HotKeyId){handled=true;ShowFront(true);}
        return IntPtr.Zero;
    }
    private void ShowFront(bool focusSearch)
    {
        Show(); WindowState=WindowState.Normal; Activate();
        if(!IsActive){Topmost=true;Topmost=false;Activate();}
        if(focusSearch){vm.SelectedTab=2;Dispatcher.BeginInvoke(new Action(()=>{Query.Focus();Keyboard.Focus(Query);Query.SelectAll();}),System.Windows.Threading.DispatcherPriority.Input);}
    }
    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if(WindowState==WindowState.Minimized&&nativeIntegration&&tray is not null) Hide();
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if(!demo&&!closing&&tray is not null){e.Cancel=true;Hide();return;}
        if(demo&&!closing){closing=true;Dispatcher.BeginInvoke(new Action(()=>System.Windows.Application.Current.Shutdown()));}
    }
    private void ResultDoubleClick(object sender,MouseButtonEventArgs e)
    {
        if(ItemsControlItemHit(e.OriginalSource as DependencyObject)) Execute(vm.OpenResultCommand);
    }
    private static bool ItemsControlItemHit(DependencyObject? node)
    {
        while(node is not null)
        {
            if(node is System.Windows.Controls.ListBoxItem) return true;
            if(node is System.Windows.Controls.ListBox) return false;
            node=node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return false;
    }
    private void AutoStartClick(object sender,RoutedEventArgs e)
    {
        if(demo)return;
        var enabled=AutoStart.IsChecked==true;
        try
        {
            if(enabled)
            {
                var app = Environment.ProcessPath ?? throw new InvalidOperationException("Путь к приложению не найден.");
                var assembly = System.IO.Path.Combine(AppContext.BaseDirectory, "WinFileOrganizer.App.dll");
                var args = string.Equals(System.IO.Path.GetFileName(app),"dotnet.exe",StringComparison.OrdinalIgnoreCase) ? " \""+assembly+"\"" : "";
                using var key=Registry.CurrentUser.CreateSubKey(RunKey,true);
                key.SetValue(RunValue,"\""+app+"\""+args,RegistryValueKind.String);
            }
            else
            {
                using var key=Registry.CurrentUser.OpenSubKey(RunKey,true);
                key?.DeleteValue(RunValue,false);
            }
        }
        catch(Exception ex)
        {
            AutoStart.IsChecked=!enabled;
            System.Windows.MessageBox.Show(this,ex.Message,"Автозапуск",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;closing=true;
        if(source is not null&&!source.IsDisposed){if(hotkey)UnregisterHotKey(source.Handle,HotKeyId);source.RemoveHook(WndProc);}
        if(tray is not null){tray.Visible=false;tray.Dispose();}
        trayMenu?.Dispose();
        productIcon?.Dispose();
    }
}