using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace PhotoTo3mf.Desktop;

public partial class MainWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private readonly EmbeddedServerHost _server = new();
    private readonly string? _startupFilePath;

    public MainWindow(string? startupFilePath = null)
    {
        _startupFilePath = startupFilePath;
        InitializeComponent();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "Paleidžiamas vietinis .NET 9 serveris...";
            await _server.StartAsync(_startupFilePath);

            StatusText.Text = "Ruošiama 3D WebView2 aplinka...";
            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PhotoTo3mf",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataFolder);

            await StudioWebView.EnsureCoreWebView2Async(env);

            StudioWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            StudioWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            StudioWebView.CoreWebView2.Settings.AreDevToolsEnabled = true;

            StudioWebView.CoreWebView2.ProcessFailed += (_, args) =>
            {
                App.LogCrash($"WebView2.ProcessFailed ({args.ProcessFailedKind})", new Exception(args.Reason.ToString()));
                Dispatcher.Invoke(() =>
                {
                    try
                    {
                        StudioWebView.Reload();
                    }
                    catch
                    {
                        // ignore
                    }
                });
            };

            StudioWebView.NavigationCompleted += (_, _) =>
            {
                LoadingOverlay.Visibility = Visibility.Collapsed;
                StudioWebView.Visibility = Visibility.Visible;
            };

            StudioWebView.CoreWebView2.Navigate(_server.BaseUrl);
        }
        catch (Exception ex)
        {
            App.LogCrash("MainWindow_Loaded", ex);
            MessageBox.Show(
                $"Nepavyko paleisti PhotoTo3mf Studio:\n\n{ex.Message}\n\nĮsitikinkite, kad Windows sistemoje įdiegtas Microsoft Edge WebView2 Runtime.",
                "PhotoTo3mf — Paleidimo klaida",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Close();
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        try
        {
            _server.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // ignore shutdown timeout
        }
    }

    private void EnableDarkTitleBar()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int dark = 1;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
