using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace RitabInspection.Desktop;

public partial class MainWindow : Window
{
    private EmbeddedBridgeHost? _bridge;
    private readonly DispatcherTimer _statusTimer;
    private bool _isFullscreen;
    private WindowStyle _savedStyle;
    private WindowState _savedState;

    public MainWindow()
    {
        InitializeComponent();

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusTimer.Tick += (_, _) => RefreshStatusBar();

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            LoadingStatusText.Text = "Starting embedded .NET 8 bridge...";
            _bridge = await EmbeddedBridgeHost.StartAsync();
            StatusBridgeText.Text = $"Bridge: {_bridge.BaseUrl}";

            LoadingStatusText.Text = "Initializing WebView2 runtime...";
            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RitabInspection",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
            await WebView.EnsureCoreWebView2Async(env);

            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            WebView.CoreWebView2.Settings.AreDevToolsEnabled = true;
            WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            WebView.CoreWebView2.Settings.IsZoomControlEnabled = false;

            WebView.NavigationCompleted += (_, args) =>
            {
                if (args.IsSuccess)
                {
                    LoadingOverlay.Visibility = Visibility.Collapsed;
                    WebView.Visibility = Visibility.Visible;
                }
                else
                {
                    LoadingStatusText.Text = $"Navigation error: {args.WebErrorStatus}";
                }
            };

            WebView.CoreWebView2.Navigate(_bridge.BaseUrl);
            RefreshStatusBar();
            _statusTimer.Start();
        }
        catch (Exception ex)
        {
            LoadingStatusText.Text = $"Startup error: {ex.Message}";
            MessageBox.Show(
                this,
                $"Failed to initialize RiTAB Inspection Station:\n\n{ex.Message}",
                "Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _statusTimer.Stop();
        if (_bridge is not null)
        {
            var bridge = _bridge;
            _bridge = null;
            await bridge.DisposeAsync();
        }
    }

    private void RefreshStatusBar()
    {
        if (_bridge is null) return;

        var st = _bridge.Router.GetStatusSnapshot();
        var isSim = !string.Equals(st.SensorMode, "DirectLan", StringComparison.OrdinalIgnoreCase);

        StatusModeText.Text = isSim ? "SIMULATED" : "DIRECT LAN";
        StatusModeBadge.Background = new SolidColorBrush(
            isSim ? Color.FromRgb(0xD9, 0x77, 0x06) : Color.FromRgb(0x05, 0x96, 0x69));

        StatusHeadText.Text = $"HEAD: {st.HeadModel}";
        StatusConnText.Text = st.Hardware.Connected
            ? $"SENSOR: connected ({st.IpAddress}:{st.Port})"
            : "SENSOR: offline";
        StatusConnText.Foreground = new SolidColorBrush(
            st.Hardware.Connected ? Color.FromRgb(0x34, 0xD3, 0x99) : Color.FromRgb(0x94, 0xA3, 0xB8));

        StatusDllText.Text = st.NativeDllPresent ? "DLL: LJS8_IF.dll OK" : "DLL: LJS8_IF.dll missing";
    }

    private async Task ClickDomButtonAsync(string elementId)
    {
        if (WebView.CoreWebView2 is null) return;
        await WebView.CoreWebView2.ExecuteScriptAsync($"document.getElementById('{elementId}')?.click();");
    }

    private async Task SetDriverModeAsync(string mode)
    {
        if (WebView.CoreWebView2 is null) return;
        await WebView.CoreWebView2.ExecuteScriptAsync(
            $"(() => {{ const s = document.getElementById('sensorDriverSelect'); if (s) {{ s.value = '{mode}'; s.dispatchEvent(new Event('change')); }} }})()");
    }

    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _savedStyle = WindowStyle;
            _savedState = WindowState;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            _isFullscreen = true;
        }
        else
        {
            WindowStyle = _savedStyle;
            WindowState = _savedState;
            _isFullscreen = false;
        }
    }

    private async void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F5:
                WebView.CoreWebView2?.Reload();
                e.Handled = true;
                break;
            case Key.F9:
                await ClickDomButtonAsync("singleScanBtn");
                e.Handled = true;
                break;
            case Key.F11:
                ToggleFullscreen();
                e.Handled = true;
                break;
            case Key.F12:
                WebView.CoreWebView2?.OpenDevToolsWindow();
                e.Handled = true;
                break;
        }
    }

    private async void MenuConnect_Click(object sender, RoutedEventArgs e) => await ClickDomButtonAsync("connectBtn");
    private async void MenuTrigger_Click(object sender, RoutedEventArgs e) => await ClickDomButtonAsync("singleScanBtn");
    private async void MenuDriverSimulated_Click(object sender, RoutedEventArgs e) => await SetDriverModeAsync("Simulated");
    private async void MenuDriverDirectLan_Click(object sender, RoutedEventArgs e) => await SetDriverModeAsync("DirectLan");
    private async void MenuExportReport_Click(object sender, RoutedEventArgs e) => await ClickDomButtonAsync("exportReportBtn");
    private async void MenuModeLive_Click(object sender, RoutedEventArgs e) => await ClickDomButtonAsync("tabModeLive");
    private async void MenuModeMimic_Click(object sender, RoutedEventArgs e) => await ClickDomButtonAsync("tabModeMimic");
    private async void MenuModeSim_Click(object sender, RoutedEventArgs e) => await ClickDomButtonAsync("tabModeSim");
    private void MenuReload_Click(object sender, RoutedEventArgs e) => WebView.CoreWebView2?.Reload();
    private void MenuFullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void MenuDevTools_Click(object sender, RoutedEventArgs e) => WebView.CoreWebView2?.OpenDevToolsWindow();
    private void MenuExit_Click(object sender, RoutedEventArgs e) => Close();

    private void MenuOpenArchive_Click(object sender, RoutedEventArgs e)
    {
        var root = _bridge?.ArchiveRoot ?? @"C:\RiTAB\Scans";
        try
        {
            Directory.CreateDirectory(root);
            Process.Start(new ProcessStartInfo
            {
                FileName = root,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open folder '{root}':\n{ex.Message}", "Archive Folder",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void MenuAbout_Click(object sender, RoutedEventArgs e)
    {
        var url = _bridge?.BaseUrl ?? "(starting)";
        MessageBox.Show(
            this,
            "RiTAB GmbH — LJ-S8000 3D Vision QC Inspection Station\n" +
            "Desktop Edition (.NET 8 WPF + WebView2)\n\n" +
            $"Embedded Bridge: {url}\n" +
            "Supports KEYENCE LJ-S640 / LJ-S320 Direct-LAN (LJS8_IF.dll)\n" +
            "and built-in Software Simulation mode.",
            "About RiTAB Inspection Station",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
