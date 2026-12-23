using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiangYiLiang.Setup;

namespace LiangYiLiang.Installer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var options = InstallerArguments.Parse(e.Args);
        if (options.Silent)
        {
            Shutdown(RunSilent(options));
            return;
        }

        if (!string.IsNullOrWhiteSpace(options.PreviewPath))
        {
            _ = RenderPreviewAsync(options);
            return;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        var window = new InstallerWindow(options);
        MainWindow = window;
        window.Show();
    }

    private static int RunSilent(InstallerArguments options)
    {
        var log = new StringBuilder();
        log.AppendLine("LiangYiLiang silent setup");
        try
        {
            using var payload = PayloadProvider.OpenPayload();
            var service = new InstallerService(SetupEnvironment.Resolve());
            var result = service.Install(payload, new InstallOptions
            {
                InstallDirectory = options.InstallDirectory,
                DesktopShortcut = options.DesktopShortcut,
                AutoStart = options.AutoStart,
                Silent = true,
            });

            log.AppendLine("success=" + (result.Success ? "true" : "false"));
            log.AppendLine("message=" + result.Message);
            log.AppendLine("directory=" + (result.InstallDirectory ?? ""));
            foreach (var warning in result.Warnings)
            {
                log.AppendLine("warning=" + warning);
            }

            WriteLog(options.LogPath, log);
            return result.Success ? 0 : 1;
        }
        catch (Exception ex)
        {
            log.AppendLine("success=false");
            log.AppendLine("message=" + ex.Message);
            log.AppendLine("error=" + ex);
            WriteLog(options.LogPath, log);
            return 1;
        }
    }

    private static void WriteLog(string? path, StringBuilder log)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var full = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(full, log.ToString(), new UTF8Encoding(false));
        }
        catch (Exception)
        {
            // Logging must never hide the real setup result.
        }
    }

    /// <summary>Used by the release checks to render the real wizard off-screen for a preview image.</summary>
    private async Task RenderPreviewAsync(InstallerArguments options)
    {
        var path = options.PreviewPath!;
        try
        {
            var window = new InstallerWindow(options)
            {
                ShowActivated = false,
                Topmost = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20000,
                Top = -20000,
            };
            MainWindow = window;
            window.Show();
            await Task.Delay(600);
            window.UpdateLayout();
            var root = (FrameworkElement)window.Content;
            var width = Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
            var height = Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF3, 0xF5, 0xF2)), null, new Rect(0, 0, width, height));
                dc.DrawRectangle(new VisualBrush(root)
                {
                    Stretch = Stretch.None,
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Top,
                }, null, new Rect(0, 0, width, height));
            }

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var full = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            using (var stream = File.Create(full))
            {
                encoder.Save(stream);
            }

            window.Close();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(path + ".error.txt", ex.ToString());
            }
            catch (Exception)
            {
                // Nothing else can be reported without a UI.
            }

            Shutdown(1);
        }
    }
}
