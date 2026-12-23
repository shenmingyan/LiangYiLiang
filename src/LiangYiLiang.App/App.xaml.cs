using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiangYiLiang.App.Diagnostics;
using LiangYiLiang.App.Services;
using LiangYiLiang.App.Views;
using LiangYiLiang.Core;
using LiangYiLiang.Setup;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;
using Forms = System.Windows.Forms;

namespace LiangYiLiang.App;

public partial class App : Application
{
    private const string MutexName = @"Local\LiangYiLiang.SingleInstance";
    private const string ShowEventName = @"Local\LiangYiLiang.ShowLine";

    private AppPaths? _paths;
    private SettingsService? _settings;
    private LineController? _controller;
    private LineWindow? _lineWindow;
    private TrayService? _tray;
    private ClipboardService? _clipboard;
    private GlobalHotkeyService? _hotkeys;
    private TrayMenuWindow? _trayMenu;
    private StartupService? _startup;
    private OcrService? _ocr;
    private SearchPalette? _searchPalette;
    private CaptureOverlayForm? _captureOverlay;
    private Drawing.Bitmap? _captureScreenshot;
    private bool _captureInProgress;
    private bool _dialogOpen;
    private bool _annotationOpen;
    private AnnotationWindow? _annotationWindow;
    private ImageViewerWindow? _imageViewer;
    private string? _pendingInitialViewPath;
    private bool _opensViewerOnStartup;
    private string[] _startupArgs = [];
    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private bool _ownsMutex;
    private volatile bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _startupArgs = e.Args;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Unhandled AppDomain exception.", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };

        if (e.Args.Length > 0 && string.Equals(e.Args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
        {
            var reportPath = e.Args.Length > 1
                ? e.Args[1]
                : Path.Combine(Path.GetTempPath(), "liangyiliang-self-test.md");
            _exiting = true;
            _ = SelfTestRunner.RunAsync(reportPath);
            return;
        }

        if (HasArgument(e.Args, "--uninstall"))
        {
            RunUninstallMode(e.Args);
            return;
        }

        if (TryGetArgumentValue(e.Args, "--ui-preview", out var previewDirectory))
        {
            _exiting = true;
            _ = RenderUiPreviewAsync(previewDirectory);
            return;
        }

        if (!TryGetArgumentValue(e.Args, "--view", out var initialViewPath)
            || string.IsNullOrWhiteSpace(initialViewPath))
        {
            initialViewPath = e.Args.FirstOrDefault(argument =>
                !argument.StartsWith("--", StringComparison.Ordinal)
                && File.Exists(argument)
                && ImageViewerRegistration.IsImagePath(argument)) ?? "";
        }

        _pendingInitialViewPath = string.IsNullOrWhiteSpace(initialViewPath) ? null : initialViewPath;
        _opensViewerOnStartup = _pendingInitialViewPath is not null;

        if (!TryAcquireSingleInstance())
        {
            Shutdown(0);
            return;
        }

        try
        {
            Forms.Application.EnableVisualStyles();
            _paths = AppPaths.CreateDefault();
            LegacyMigrationResult migrated;
            try
            {
                migrated = LegacyDataMigration.MigrateIfPresent(
                    LegacyDataMigration.ResolveLegacyDirectory(), _paths.DataDirectory);
            }
            catch (Exception ex)
            {
                migrated = new LegacyMigrationResult([], ["迁移旧数据失败：" + ex.Message]);
            }

            _paths.EnsureCreated();
            AppLog.Initialize(_paths);
            AppLog.Info("Starting LiangYiLiang.");
            if (migrated.Moved.Count > 0)
            {
                AppLog.Info("Moved legacy data into the installation folder: " + string.Join(", ", migrated.Moved));
            }

            foreach (var warning in migrated.Warnings)
            {
                AppLog.Warn(warning);
            }

            _startup = new StartupService();
            _settings = new SettingsService(_paths);
            _settings.Load();
            _ocr = new OcrService();
            _controller = new LineController(_paths, new LineStore(_paths), _settings, new ShellFileDisposer(), _ocr);
            _controller.Load();
            _clipboard = new ClipboardService();
            _controller.OnSelfCopied = _clipboard.SkipCurrentSequence;
            _controller.UserNotification += OnUserNotification;

            _lineWindow = new LineWindow(_controller);
            _lineWindow.SearchRequested += OpenSearch;
            _lineWindow.AnnotateRequested += OnAnnotateRequested;
            _lineWindow.EditTextRequested += OnEditTextRequested;
            _lineWindow.ViewImageRequested += path => OpenImageViewer(path);
            new WindowInteropHelper(_lineWindow).EnsureHandle();

            _hotkeys = new GlobalHotkeyService(_lineWindow);
            _hotkeys.Pressed += OnHotkeyPressed;
            _hotkeys.Configure(_settings.Current);
            AppLog.Info("Hotkeys: " + _hotkeys.DescribeRegistration());

            _tray = new TrayService(new TrayActions
            {
                ToggleLine = ToggleLineFromTray,
                TakeScreenshot = TriggerScreenshot,
                OpenSearch = OpenSearch,
                ToggleClipboard = ToggleClipboard,
                ToggleStartup = ToggleStartup,
                ClearAll = () => _controller?.Clear(),
                OpenSettings = OpenSettings,
                OpenDataFolder = OpenDataFolder,
                OpenAbout = OpenAbout,
                Exit = () => Shutdown(0),
                OpenTrayMenu = OpenTrayMenu,
                ItemCount = () => _controller?.Items.Count ?? 0,
                IsLineVisible = () => _lineWindow?.IsRevealed == true,
                Settings = () => _settings!.Current,
                IsStartupEnabled = () => _startup?.IsEnabled() == true,
            });

            _controller.ItemsChanged += OnItemsChanged;
            _clipboard.TextCopied += OnClipboardText;
            _clipboard.ImageCopied += OnClipboardImage;
            SyncClipboardService();

            _controller.ResumePendingOcr();
            _tray.UpdateCount(_controller.Items.Count);

            if (!_settings.Current.Welcomed)
            {
                if (HasStartupArg("--no-welcome"))
                {
                    _settings.Update(settings => settings.Welcomed = true);
                }
                else
                {
                    _settings.Update(settings => settings.Welcomed = true);
                    _lineWindow.ShowWelcomeOnce();
                }
            }
            else if (_controller.Items.Count > 0 && _settings.Current.PeeksAtNew && !HasStartupArg("--show")
                     && !HasStartupArg("--search") && !HasStartupArg("--screenshot") && !HasStartupArg("--capture-region")
                     && !HasStartupArg("--autostart") && !_opensViewerOnStartup)
            {
                _lineWindow.PeekOnStartup();
            }

            if (HasStartupArg("--show") || HasStartupArg("--search") || HasStartupArg("--screenshot") || HasStartupArg("--capture-region"))
            {
                Dispatcher.BeginInvoke(new Action(RunStartupActions), DispatcherPriority.ApplicationIdle);
            }

            var viewerPath = _pendingInitialViewPath;
            _pendingInitialViewPath = null;
            if (_opensViewerOnStartup)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!string.IsNullOrWhiteSpace(viewerPath) && File.Exists(viewerPath))
                    {
                        OpenImageViewer(viewerPath);
                    }
                    else
                    {
                        OpenImageViewer(null, promptOpen: true);
                    }
                }), DispatcherPriority.ApplicationIdle);
            }

            Dispatcher.BeginInvoke(new Action(() => DrainOpenImageRequests()), DispatcherPriority.ApplicationIdle);
        }
        catch (Exception ex)
        {
            AppLog.Error("Startup failed.", ex);
            MessageBox.Show("LiangYiLiang 启动失败：\n" + ex.Message, "LiangYiLiang", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private bool TryAcquireSingleInstance()
    {
        try
        {
            _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
            if (createdNew)
            {
                _ownsMutex = true;
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                var thread = new Thread(SignalLoop) { IsBackground = true, Name = "LiangYiLiang single-instance" };
                thread.Start();
                return true;
            }

            if (!string.IsNullOrWhiteSpace(_pendingInitialViewPath))
            {
                TryQueueOpenImageRequest(_pendingInitialViewPath);
            }

            try
            {
                using var existing = EventWaitHandle.OpenExisting(ShowEventName);
                existing.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                // The first instance is still starting and has not created its event yet.
            }

            _mutex.Dispose();
            _mutex = null;
            return false;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Single-instance check failed; continuing without it. " + ex.Message);
            _mutex?.Dispose();
            _mutex = null;
            return true;
        }
    }

    private static bool TryQueueOpenImageRequest(string path)
    {
        try
        {
            var directory = Path.Combine(AppPaths.CreateDefault().DataDirectory, "OpenRequests");
            Directory.CreateDirectory(directory);
            var destination = Path.Combine(directory,
                $"open-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.txt");
            var temporary = destination + ".tmp";
            File.WriteAllText(temporary, Path.GetFullPath(path), new UTF8Encoding(false));
            File.Move(temporary, destination, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Runs on the UI thread; second instances drop open-image paths in the data folder.</summary>
    private bool DrainOpenImageRequests()
    {
        if (_paths is null)
        {
            return false;
        }

        var directory = Path.Combine(_paths.DataDirectory, "OpenRequests");
        if (!Directory.Exists(directory))
        {
            return false;
        }

        var opened = false;
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "open-*.txt").OrderBy(path => path, StringComparer.Ordinal).ToList())
            {
                try
                {
                    var path = File.ReadAllText(file).Trim();
                    File.Delete(file);
                    if (path.Length > 0 && File.Exists(path))
                    {
                        OpenImageViewer(path);
                        opened = true;
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Warn("Could not process a queued image-open request: " + ex.Message);
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception)
                    {
                        // A later request or restart can retry.
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Could not scan queued image-open requests: " + ex.Message);
        }

        return opened;
    }

    private static bool HasArgument(string[] args, string name)
    {
        foreach (var arg in args)
        {
            if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>`LiangYiLiang.exe --uninstall` and the Start Menu uninstall shortcut end up here.</summary>
    private void RunUninstallMode(string[] args)
    {
        _exiting = true;
        var silent = HasArgument(args, "/S") || HasArgument(args, "--silent");
        var removeData = HasArgument(args, "/REMOVEDATA") || HasArgument(args, "--remove-data");
        try
        {
            var installDirectory = UninstallerService.NormalizeDirectory(AppContext.BaseDirectory);
            if (!UninstallerService.TryLoadManifest(installDirectory, out var manifest, out var error) || manifest is null)
            {
                if (!silent)
                {
                    MessageBox.Show(error, "卸载 LiangYiLiang", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                Shutdown(1);
                return;
            }

            var dataDirectory = AppPaths.CreateDefault().DataDirectory;
            var service = new UninstallerService(SetupEnvironment.Resolve());
            if (silent)
            {
                var result = service.Uninstall(installDirectory, new UninstallOptions
                {
                    RemoveData = removeData,
                    DataDirectory = dataDirectory,
                    ScheduleFolderRemoval = true,
                });
                Shutdown(result.Success ? 0 : 1);
                return;
            }

            var window = new UninstallWindow(installDirectory, manifest, dataDirectory, service);
            window.ShowDialog();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            AppLog.Error("Uninstall mode failed.", ex);
            if (!silent)
            {
                MessageBox.Show("卸载没有完成：\n" + ex.Message, "卸载 LiangYiLiang", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            Shutdown(1);
        }
    }

    private void SignalLoop()
    {
        var handle = _showEvent;
        if (handle is null)
        {
            return;
        }

        while (!_exiting)
        {
            try
            {
                if (!handle.WaitOne(400))
                {
                    continue;
                }
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (_exiting)
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                var openedViewer = DrainOpenImageRequests();
                if (!openedViewer && _lineWindow is { IsRevealed: false } && !_dialogOpen)
                {
                    _lineWindow.ToggleFromUser();
                }
            }));
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exiting = true;
        try
        {
            _hotkeys?.Dispose();
            _captureOverlay?.Close();
            _captureScreenshot?.Dispose();
            _searchPalette?.ClosePermanently();
            _clipboard?.Dispose();
            _trayMenu?.CloseTree();
            _tray?.Dispose();
            _imageViewer?.Close();
            _lineWindow?.Close();
            _showEvent?.Set();
            _showEvent?.Dispose();
            if (_ownsMutex)
            {
                _mutex?.ReleaseMutex();
            }

            _mutex?.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Error("Error during exit.", ex);
        }

        AppLog.Info("Exited.");
        base.OnExit(e);
    }

    // MARK: Events

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("UI exception.", e.Exception);
        e.Handled = true;
        _tray?.ShowBalloon("刚才的操作出了点问题，详细原因已写入本地日志。", Forms.ToolTipIcon.Warning);
    }

    private void OnUserNotification(string message)
    {
        _tray?.ShowBalloon(message, Forms.ToolTipIcon.Warning);
    }

    private void OnItemsChanged()
    {
        _tray?.UpdateCount(_controller?.Items.Count ?? 0);
    }

    private void OnClipboardText(string text)
    {
        if (_controller is null || _settings is null || !ClipboardClassifier.TryClassify(text, out var classification))
        {
            return;
        }

        var current = _settings.Current;
        if ((classification.Kind == ItemKind.Link && !current.ClipboardLinks)
            || (classification.Kind == ItemKind.Text && !current.ClipboardText))
        {
            return;
        }

        _controller.AddTextOrLink(text);
    }

    private void OnClipboardImage(BitmapSource image)
    {
        if (_settings?.Current.ClipboardImages == true)
        {
            _controller?.AddImage(image, ItemKind.Image, dedupe: true);
        }
    }

    private void OnHotkeyPressed(GlobalHotkey hotkey)
    {
        if (_captureInProgress)
        {
            return;
        }

        var screenshotDuringAnnotation = hotkey == GlobalHotkey.Screenshot && _annotationOpen;
        if (_dialogOpen && !screenshotDuringAnnotation)
        {
            return;
        }

        if (_searchPalette is { IsVisible: true })
        {
            _searchPalette.Dismiss();
            return;
        }

        switch (hotkey)
        {
            case GlobalHotkey.ToggleLine:
                _lineWindow?.ToggleFromUser();
                break;
            case GlobalHotkey.Screenshot:
                TriggerScreenshot();
                break;
            case GlobalHotkey.Search:
                OpenSearch();
                break;
        }
    }

    private bool HasStartupArg(string name)
    {
        foreach (var arg in _startupArgs)
        {
            if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void RunStartupActions()
    {
        for (var i = 0; i < _startupArgs.Length; i++)
        {
            var arg = _startupArgs[i];
            if (string.Equals(arg, "--show", StringComparison.OrdinalIgnoreCase))
            {
                if (_lineWindow is { IsRevealed: false })
                {
                    _lineWindow.ToggleFromUser();
                }
            }
            else if (string.Equals(arg, "--search", StringComparison.OrdinalIgnoreCase))
            {
                OpenSearch();
            }
            else if (string.Equals(arg, "--screenshot", StringComparison.OrdinalIgnoreCase))
            {
                TriggerScreenshot();
            }
            else if (string.Equals(arg, "--capture-region", StringComparison.OrdinalIgnoreCase)
                     && i + 1 < _startupArgs.Length)
            {
                i++;
                if (TryParseRegion(_startupArgs[i], out var region))
                {
                    _ = CaptureRegionToLineAsync(region);
                }
                else
                {
                    AppLog.Warn("Ignored --capture-region: expected x,y,w,h.");
                }
            }
        }
    }

    private static bool TryParseRegion(string spec, out Drawing.Rectangle region)
    {
        region = default;
        var parts = spec.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4
            || !int.TryParse(parts[0], out var x) || !int.TryParse(parts[1], out var y)
            || !int.TryParse(parts[2], out var width) || !int.TryParse(parts[3], out var height)
            || width < 2 || height < 2)
        {
            return false;
        }

        region = new Drawing.Rectangle(x, y, width, height);
        return true;
    }

    /// <summary>Diagnostics / automation entry: capture a physical-pixel region into the line without an overlay.</summary>
    private async Task CaptureRegionToLineAsync(Drawing.Rectangle region)
    {
        if (_captureInProgress || _dialogOpen || _lineWindow is null || _controller is null)
        {
            return;
        }

        _captureInProgress = true;
        var holdStarted = false;
        try
        {
            if (_searchPalette is { IsVisible: true })
            {
                _searchPalette.Dismiss();
            }

            var lineWasRevealed = _lineWindow.BeginScreenshotHold();
            holdStarted = true;

            await Task.Delay(180);
            var bounds = Forms.SystemInformation.VirtualScreen;
            var relative = new Drawing.Rectangle(region.X - bounds.Left, region.Y - bounds.Top, region.Width, region.Height);
            relative.Intersect(new Drawing.Rectangle(0, 0, bounds.Width, bounds.Height));
            if (relative.Width < 2 || relative.Height < 2)
            {
                throw new InvalidOperationException("所选区域不在屏幕内。");
            }

            using var full = new Drawing.Bitmap(bounds.Width, bounds.Height, DrawingImaging.PixelFormat.Format32bppArgb);
            using (var graphics = Drawing.Graphics.FromImage(full))
            {
                graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
            }

            using var cropped = full.Clone(relative, full.PixelFormat);
            var bitmap = ImageCodec.FromDrawingBitmap(cropped);
            AddScreenshotAndCopy(bitmap);
            AppLog.Info($"Captured a {relative.Width}x{relative.Height} region into the line.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Region capture failed.", ex);
            _tray?.ShowBalloon("截图失败：" + ex.Message, Forms.ToolTipIcon.Warning);
        }
        finally
        {
            if (holdStarted)
            {
                _lineWindow?.EndScreenshotHold();
            }

            _captureInProgress = false;
        }
    }

    // MARK: Tray actions

    /// <summary>Every finished screenshot is hung on the line and copied to the clipboard immediately.</summary>
    private void AddScreenshotAndCopy(BitmapSource bitmap)
    {
        if (_controller is null)
        {
            return;
        }

        var item = _controller.AddImage(bitmap, ItemKind.Screenshot, dedupe: false);
        if (item is not null && _settings?.Current.AutoCopyScreenshots == true && _controller.CopyItem(item.Id))
        {
            AppLog.Info("Screenshot copied to clipboard.");
        }
    }

    private void ToggleLineFromTray()
    {
        if (_searchPalette is { IsVisible: true })
        {
            _searchPalette.Dismiss();
        }

        _lineWindow?.ToggleFromUser();
    }

    private void ToggleClipboard()
    {
        if (_settings is null || _clipboard is null)
        {
            return;
        }

        var enabled = !_settings.Current.ClipboardWatchEnabled;
        _settings.Update(settings =>
        {
            settings.ClipboardImages = enabled;
            settings.ClipboardText = enabled;
            settings.ClipboardLinks = enabled;
        });
        SyncClipboardService();

        _tray?.ShowBalloon(enabled ? "已开始自动挂上复制的文本、链接和图片。" : "已暂停自动挂上复制内容。");
    }

    private void SyncClipboardService()
    {
        if (_clipboard is null || _settings is null)
        {
            return;
        }

        if (_settings.Current.ClipboardWatchEnabled)
        {
            if (!_clipboard.IsRunning)
            {
                _clipboard.Start();
            }
        }
        else
        {
            _clipboard.Stop();
        }
    }

    private void ApplySettingsChanged()
    {
        SyncClipboardService();
        _controller?.SettingsChanged();
        _lineWindow?.RefreshSettings();
        _tray?.UpdateCount(_controller?.Items.Count ?? 0);
    }

    private void ToggleStartup()
    {
        if (_startup is null)
        {
            return;
        }

        var enable = !_startup.IsEnabled();
        if (!_startup.SetEnabled(enable))
        {
            _tray?.ShowBalloon("无法更改开机自启，请检查当前用户的启动项权限。", Forms.ToolTipIcon.Warning);
        }
    }

    private void OpenDataFolder()
    {
        if (_paths is null)
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_paths.DataDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the data folder.", ex);
        }
    }

    private void OpenSettings()
    {
        if (_settings is null || _controller is null || _startup is null)
        {
            return;
        }

        RunModal(() =>
        {
            var window = new SettingsWindow(_settings, _controller, _startup, _hotkeys, ApplySettingsChanged);
            window.ShowDialog();
        });
    }

    // MARK: macOS-style tray menu

    private static string HotkeyDisplay(string? text)
    {
        return string.IsNullOrWhiteSpace(text) ? "" : HotkeyGesture.Parse(text)?.ToDisplayString() ?? "";
    }

    private void OpenTrayMenu()
    {
        if (_settings is null || _controller is null)
        {
            return;
        }

        try
        {
            _trayMenu?.CloseTree();
            var menu = new TrayMenuWindow(BuildTrayMenuEntries(), entriesProvider: BuildTrayMenuEntries);
            _trayMenu = menu;
            menu.Closed += (_, _) =>
            {
                if (ReferenceEquals(_trayMenu, menu))
                {
                    _trayMenu = null;
                }

            };
            menu.Show();
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the tray menu.", ex);
            _tray?.ShowBalloon("菜单打开失败，详细原因已写入本地日志。", Forms.ToolTipIcon.Warning);
        }
    }

    private void ApplyTraySetting(Action<AppSettings> change)
    {
        if (_settings is null)
        {
            return;
        }

        _settings.Update(change);
        ApplySettingsChanged();
    }

    private void OpenImageViewer(string? path = null, bool promptOpen = false)
    {
        try
        {
            if (_imageViewer is { IsLoaded: true } existing)
            {
                if (existing.WindowState == WindowState.Minimized)
                {
                    existing.WindowState = WindowState.Normal;
                }

                if (promptOpen)
                {
                    existing.PromptOpenFile();
                }
                else if (!string.IsNullOrWhiteSpace(path))
                {
                    existing.RequestOpenFile(path);
                }

                existing.Activate();
                return;
            }

            var viewer = new ImageViewerWindow(path, promptOpen);
            viewer.EditRequested += OnViewerEditRequested;
            _imageViewer = viewer;
            viewer.Closed += (_, _) =>
            {
                if (ReferenceEquals(_imageViewer, viewer))
                {
                    _imageViewer = null;
                }
            };
            viewer.Show();
            viewer.Activate();
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the built-in image viewer.", ex);
            _tray?.ShowBalloon("图片查看器打开失败：" + ex.Message, Forms.ToolTipIcon.Warning);
        }
    }

    private void SetDefaultImageViewer()
    {
        try
        {
            ImageViewerRegistration.Register(claimUnassigned: true);
            if (ImageViewerRegistration.IsDefaultViewer())
            {
                _tray?.ShowBalloon("LiangYiLiang 已经是默认图片查看器。", Forms.ToolTipIcon.Info);
                return;
            }

            if (ImageViewerRegistration.OpenDefaultAppsSettings())
            {
                _tray?.ShowBalloon("已登记为图片查看器。请在打开的 Windows 默认应用页面把“LiangYiLiang 图片查看器”设为默认；微信、QQ 等软件内部看图不受影响。",
                    Forms.ToolTipIcon.Info);
            }
            else
            {
                MessageBox.Show(
                    "已登记为图片查看器，但无法自动打开 Windows 设置。\n请打开 设置 → 应用 → 默认应用，搜索 LiangYiLiang 图片查看器并设为默认。",
                    "设为默认图片查看器", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not register the default image viewer.", ex);
            _tray?.ShowBalloon("登记图片查看器失败：" + ex.Message, Forms.ToolTipIcon.Warning);
        }
    }

    private IReadOnlyList<MacMenuEntry> BuildTrayMenuEntries()
    {
        var current = _settings!.Current;
        var entries = new List<MacMenuEntry>
        {
            new()
            {
                Text = _lineWindow?.IsRevealed == true ? "隐藏晾衣绳" : "显示晾衣绳",
                Shortcut = HotkeyDisplay(current.ToggleLineHotkey),
                Invoke = () => ToggleLineFromTray(),
                Preview = OptionPreviewKind.Line,
                PreviewCaption = "晾衣绳",
            },
            new()
            {
                Text = "在晾衣绳上搜索",
                Shortcut = HotkeyDisplay(current.SearchHotkey),
                Invoke = OpenSearch,
            },
            new()
            {
                Text = "挂回去",
                Shortcut = "Ctrl+Z",
                IsEnabled = false,
            },
            new()
            {
                Text = "全部取下",
                Invoke = () => _controller?.Clear(),
                IsEnabled = _controller is null || _controller.Items.Count > 0,
            },
            MacMenuEntry.Divider,
            MacMenuEntry.Header("截图"),
            new()
            {
                Text = "接管截图",
                IsChecked = current.ScreenshotsEnabled,
                KeepMenuOpen = true,
                Invoke = () => ApplyTraySetting(settings => settings.ScreenshotsEnabled = !settings.ScreenshotsEnabled),
                Preview = OptionPreviewKind.Screenshot,
                PreviewCaption = "接管截图",
            },
            new()
            {
                Text = "自动复制每张截图",
                IsChecked = current.AutoCopyScreenshots,
                KeepMenuOpen = true,
                Invoke = () => ApplyTraySetting(settings => settings.AutoCopyScreenshots = !settings.AutoCopyScreenshots),
                Preview = OptionPreviewKind.AutoCopy,
                PreviewCaption = "自动复制每张截图",
            },
            new()
            {
                Text = "打开截图文件夹",
                Invoke = OpenScreenshotFolder,
                Preview = OptionPreviewKind.ScreenshotFolder,
                PreviewCaption = "截图保存文件夹",
            },
            new()
            {
                Text = "设为默认图片查看器",
                IsChecked = ImageViewerRegistration.IsDefaultViewer(),
                Invoke = SetDefaultImageViewer,
            },
            MacMenuEntry.Divider,
            MacMenuEntry.Header("挂上复制的内容"),
            ClipboardMenuRow("图片", current.ClipboardImages, OptionPreviewKind.ClipboardImages, () =>
                ApplyTraySetting(settings => settings.ClipboardImages = !settings.ClipboardImages)),
            ClipboardMenuRow("文字", current.ClipboardText, OptionPreviewKind.ClipboardText, () =>
                ApplyTraySetting(settings => settings.ClipboardText = !settings.ClipboardText)),
            ClipboardMenuRow("链接", current.ClipboardLinks, OptionPreviewKind.ClipboardLinks, () =>
                ApplyTraySetting(settings => settings.ClipboardLinks = !settings.ClipboardLinks)),
            MacMenuEntry.Divider,
            new()
            {
                Text = "放下晾衣绳",
                Preview = OptionPreviewKind.TopEdge,
                PreviewCaption = "放下晾衣绳",
                Items =
                [
                    new()
                    {
                        Text = "鼠标移到屏幕顶部时滑出",
                        IsChecked = current.OpensFromTopEdge,
                        KeepMenuOpen = true,
                        Invoke = () => ApplyTraySetting(settings => settings.OpensFromTopEdge = !settings.OpensFromTopEdge),
                        Preview = OptionPreviewKind.TopEdge,
                        PreviewCaption = "鼠标移到屏幕顶部时滑出",
                    },
                    new()
                    {
                        Text = "有新内容时自动探出",
                        IsChecked = current.PeeksAtNew,
                        KeepMenuOpen = true,
                        Invoke = () => ApplyTraySetting(settings => settings.PeeksAtNew = !settings.PeeksAtNew),
                        Preview = OptionPreviewKind.Peek,
                        PreviewCaption = "有新内容时自动探出",
                    },
                ],
            },
            new()
            {
                Text = "绳上保留",
                Preview = OptionPreviewKind.KeepFit,
                PreviewCaption = "绳上保留",
                Items =
                [
                    KeepMenuRow("放得下的数量", 0, OptionPreviewKind.KeepFit, current.KeepOnLine),
                    KeepMenuRow("保留 25 项", 25, OptionPreviewKind.Keep25, current.KeepOnLine),
                    KeepMenuRow("保留 50 项", 50, OptionPreviewKind.Keep50, current.KeepOnLine),
                    KeepMenuRow("保留 100 项", 100, OptionPreviewKind.Keep100, current.KeepOnLine),
                ],
            },
            new()
            {
                Text = "大小",
                Preview = OptionPreviewKind.Medium,
                PreviewCaption = "卡片大小",
                Items =
                [
                    SizeMenuRow("小", "small", OptionPreviewKind.Small, current.Size),
                    SizeMenuRow("中", "medium", OptionPreviewKind.Medium, current.Size),
                    SizeMenuRow("大", "large", OptionPreviewKind.Large, current.Size),
                ],
            },
            new()
            {
                Text = "悬停时放大",
                IsChecked = current.HoverMagnify,
                KeepMenuOpen = true,
                Invoke = () => ApplyTraySetting(settings => settings.HoverMagnify = !settings.HoverMagnify),
                Preview = OptionPreviewKind.HoverMagnify,
                PreviewCaption = "悬停时放大",
            },
            new()
            {
                Text = "快捷键",
                Preview = OptionPreviewKind.Hotkey,
                PreviewCaption = "快捷键",
                Items =
                [
                    new()
                    {
                        Text = "更改快捷键…",
                        Invoke = OpenSettings,
                        Preview = OptionPreviewKind.Hotkey,
                        PreviewCaption = "更改快捷键",
                    },
                    new() { Text = "显示 / 隐藏  " + HotkeyDisplay(current.ToggleLineHotkey), IsEnabled = false },
                    new() { Text = "区域截图  " + HotkeyDisplay(current.ScreenshotHotkey), IsEnabled = false },
                    new() { Text = "搜索  " + HotkeyDisplay(current.SearchHotkey), IsEnabled = false },
                ],
            },
            MacMenuEntry.Divider,
            new()
            {
                Text = "开机自启",
                IsChecked = _startup?.IsEnabled() == true,
                KeepMenuOpen = true,
                Invoke = ToggleStartup,
                Preview = OptionPreviewKind.Startup,
                PreviewCaption = "开机自启",
            },
            MacMenuEntry.Divider,
            new()
            {
                Text = "退出 LiangYiLiang",
                Invoke = () => Shutdown(0),
            },
        };
        return entries;
    }

    private static MacMenuEntry ClipboardMenuRow(string name, bool isChecked, OptionPreviewKind preview, Action invoke)
    {
        return new MacMenuEntry
        {
            Text = name,
            IsChecked = isChecked,
            KeepMenuOpen = true,
            Invoke = invoke,
            Preview = preview,
            PreviewCaption = "挂上复制的内容 · " + name,
        };
    }

    private MacMenuEntry KeepMenuRow(string text, int value, OptionPreviewKind preview, int current)
    {
        return new MacMenuEntry
        {
            Text = text,
            IsChecked = current == value,
            KeepMenuOpen = true,
            Invoke = () => ApplyTraySetting(settings => settings.KeepOnLine = value),
            Preview = preview,
            PreviewCaption = text,
        };
    }

    private MacMenuEntry SizeMenuRow(string text, string value, OptionPreviewKind preview, string current)
    {
        return new MacMenuEntry
        {
            Text = text,
            IsChecked = string.Equals(current, value, StringComparison.Ordinal),
            KeepMenuOpen = true,
            Invoke = () => ApplyTraySetting(settings => settings.Size = value),
            Preview = preview,
            PreviewCaption = "卡片大小 · " + text,
        };
    }

    private void OpenScreenshotFolder()
    {
        if (_controller is null)
        {
            return;
        }

        try
        {
            var folder = _controller.ScreenshotDirectory;
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the screenshot folder.", ex);
            _tray?.ShowBalloon("无法打开截图保存文件夹：" + ex.Message, Forms.ToolTipIcon.Warning);
        }
    }

    private void OpenAbout()
    {
        RunModal(() => new AboutWindow().ShowDialog());
    }

    private void RunModal(Action show)
    {
        if (_dialogOpen)
        {
            return;
        }

        _dialogOpen = true;
        _lineWindow?.BeginModal();
        try
        {
            show();
        }
        catch (Exception ex)
        {
            AppLog.Error("A dialog failed.", ex);
            _tray?.ShowBalloon("窗口打开失败，详细原因已写入本地日志。", Forms.ToolTipIcon.Warning);
        }
        finally
        {
            _dialogOpen = false;
            _lineWindow?.EndModal();
        }
    }

    private void OpenSearch()
    {
        if (_controller is null || _lineWindow is null || _dialogOpen || _captureInProgress)
        {
            return;
        }

        try
        {
            if (_searchPalette is { IsVisible: true })
            {
                _searchPalette.Activate();
                return;
            }

            if (_searchPalette is null)
            {
                _searchPalette = new SearchPalette(_controller);
                _searchPalette.Dismissed += () => _lineWindow?.EndOverlay();
            }

            _lineWindow.BeginOverlay();
            _searchPalette.Open();
            AppLog.Info("Search palette opened.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open search.", ex);
            _lineWindow.EndOverlay();
            _tray?.ShowBalloon("搜索窗口打开失败，详细原因已写入本地日志。", Forms.ToolTipIcon.Warning);
        }
    }

    private void OnAnnotateRequested(LineItem item)
    {
        if (_controller is null || _dialogOpen)
        {
            return;
        }

        string? createdItemId = null;
        _annotationOpen = true;
        try
        {
            RunModal(() =>
            {
                var window = new AnnotationWindow(_controller, item);
                _annotationWindow = window;
                window.ShowDialog();
                createdItemId = window.CreatedItemId;
                _annotationWindow = null;
            });
            if (createdItemId is not null && _controller.Find(createdItemId) is not null)
            {
                _lineWindow?.PeekAfterAnnotation();
            }

            _imageViewer?.ReloadCurrent();
        }
        finally
        {
            _annotationWindow = null;
            _annotationOpen = false;
        }
    }

    private void OnViewerEditRequested(string path)
    {
        if (_controller is null || _dialogOpen || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                return;
            }

            var item = _controller.Items.FirstOrDefault(candidate =>
            {
                if (!candidate.IsImage)
                {
                    return false;
                }

                var candidatePath = _controller.GetImagePath(candidate);
                return candidatePath is not null
                    && string.Equals(Path.GetFullPath(candidatePath), fullPath, StringComparison.OrdinalIgnoreCase);
            });
            if (item is null)
            {
                var bitmap = ImageCodec.LoadFull(fullPath);
                item = _controller.AddImage(bitmap, ItemKind.Image, dedupe: false);
            }

            if (item is not null)
            {
                OnAnnotateRequested(item);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the annotation editor from the image viewer.", ex);
            _tray?.ShowBalloon("无法打开标注器：" + ex.Message, Forms.ToolTipIcon.Warning);
        }
    }

    private void OnEditTextRequested(LineItem item)
    {
        if (_controller is null)
        {
            return;
        }

        RunModal(() => new TextEditWindow(_controller, item).ShowDialog());
    }

    private async void TriggerScreenshot()
    {
        if (_captureInProgress || (_dialogOpen && !_annotationOpen) || _lineWindow is null || _controller is null)
        {
            return;
        }

        if (_settings?.Current.ScreenshotsEnabled == false)
        {
            return;
        }

        if (_searchPalette is { IsVisible: true })
        {
            _searchPalette.Dismiss();
        }

        _captureInProgress = true;
        var holdStarted = false;
        Drawing.Bitmap? shot = null;
        CaptureOverlayForm? overlay = null;
        try
        {
            var lineWasRevealed = _lineWindow.BeginScreenshotHold();
            holdStarted = true;

            await Task.Delay(160);

            var bounds = Forms.SystemInformation.VirtualScreen;
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                throw new InvalidOperationException("没有可用的显示器。");
            }

            shot = new Drawing.Bitmap(bounds.Width, bounds.Height, DrawingImaging.PixelFormat.Format32bppArgb);
            using (var graphics = Drawing.Graphics.FromImage(shot))
            {
                graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
            }

            _captureScreenshot = shot;
            overlay = new CaptureOverlayForm(shot, bounds);
            _captureOverlay = overlay;
            var completion = new TaskCompletionSource<System.Windows.Rect?>();
            overlay.RegionSelected += region => completion.TrySetResult(
                new System.Windows.Rect(region.X, region.Y, region.Width, region.Height));
            overlay.Cancelled += () => completion.TrySetResult(null);
            overlay.FormClosed += (_, _) => completion.TrySetResult(null);
            overlay.Show();
            var chosen = await completion.Task;
            if (chosen is { Width: > 0, Height: > 0 } rect)
            {
                using var cropped = shot.Clone(
                    new Drawing.Rectangle((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height),
                    shot.PixelFormat);
                var bitmap = ImageCodec.FromDrawingBitmap(cropped);
                AddScreenshotAndCopy(bitmap);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Screenshot capture failed.", ex);
            _tray?.ShowBalloon("截图失败：" + ex.Message, Forms.ToolTipIcon.Warning);
        }
        finally
        {
            _captureOverlay = null;
            _captureScreenshot = null;
            try
            {
                overlay?.Close();
            }
            catch (Exception)
            {
                // The overlay may already be gone.
            }

            shot?.Dispose();
            if (holdStarted)
            {
                _lineWindow?.EndScreenshotHold();
            }

            if (_annotationWindow is { IsVisible: true } annotation)
            {
                try
                {
                    annotation.Activate();
                }
                catch (Exception)
                {
                    // Closing the annotation window at this moment is fine.
                }
            }

            _captureInProgress = false;
        }
    }

    // MARK: Visual previews for release checks

    private static bool TryGetArgumentValue(string[] args, string name, out string value)
    {
        value = "";
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                value = args[i + 1];
                return true;
            }
        }

        return false;
    }

    private async Task RenderUiPreviewAsync(string outputDirectory)
    {
        try
        {
            Directory.CreateDirectory(outputDirectory);
            var tempData = Path.Combine(Path.GetTempPath(), "lyl-ui-preview-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempData);
            try
            {
                _settings = new SettingsService(new AppPaths(tempData));
                _settings.Load();
                _startup = new StartupService();
                var menu = TrayMenuWindow.CreatePreview(BuildTrayMenuEntries());
                await SaveWindowSnapshotAsync(menu, Path.Combine(outputDirectory, "tray-menu-preview.png"));
                var paths = new AppPaths(tempData);
                _controller = new LineController(paths, new LineStore(paths), _settings, new ShellFileDisposer(), null);
                _controller.Load();
                var settingsPreview = new SettingsWindow(_settings, _controller, _startup, null, () => { });
                if (settingsPreview.FindName("DataPathText") is System.Windows.Controls.TextBlock dataPath)
                {
                    dataPath.Text = @"D:\Liangyiliang";
                }

                if (settingsPreview.FindName("ScreenshotPathText") is System.Windows.Controls.TextBlock screenshotPath)
                {
                    screenshotPath.Text = @"D:\Liangyiliang\Images";
                }

                if (settingsPreview.FindName("OcrStatusText") is System.Windows.Controls.TextBlock ocrStatus)
                {
                    ocrStatus.Text = "已就绪：简体中文(中国大陆)（zh-Hans-CN）。";
                    ocrStatus.Foreground = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(40, 117, 94));
                }

                await SaveWindowSnapshotAsync(settingsPreview, Path.Combine(outputDirectory, "settings-preview.png"));
                var sampleImage = Path.Combine(outputDirectory, "self-test-artifacts", "line-preview.png");
                if (File.Exists(sampleImage))
                {
                    var viewerPreview = new ImageViewerWindow(sampleImage);
                    await SaveWindowSnapshotAsync(viewerPreview, Path.Combine(outputDirectory, "image-viewer-preview.png"));
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(tempData, recursive: true);
                }
                catch (IOException)
                {
                    // Temporary preview data is best-effort cleanup.
                }
            }

            Shutdown(0);
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(Path.Combine(outputDirectory, "ui-preview-error.txt"), ex.ToString());
            }
            catch (Exception)
            {
                // No UI to report the failure without a log.
            }

            Shutdown(1);
        }
    }

    private static async Task SaveWindowSnapshotAsync(Window window, string path)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowActivated = false;
        window.Show();
        await Task.Delay(400);
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        var width = Math.Max(1, (int)Math.Ceiling(content.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(content.ActualHeight));
        var background = new System.Windows.Media.LinearGradientBrush(
            System.Windows.Media.Color.FromRgb(0xE7, 0xE6, 0xF6),
            System.Windows.Media.Color.FromRgb(0xF8, 0xEC, 0xF1), 90);
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(content)
            {
                Stretch = System.Windows.Media.Stretch.None,
                AlignmentX = System.Windows.Media.AlignmentX.Left,
                AlignmentY = System.Windows.Media.AlignmentY.Top,
            }, null, new Rect(0, 0, width, height));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        if (window is TrayMenuWindow menu)
        {
            menu.CloseTree();
        }
        else
        {
            window.Close();
        }
    }
}
