using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LiangYiLiang.App.Services;
using LiangYiLiang.Core;

namespace LiangYiLiang.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private readonly LineController _controller;
    private readonly StartupService _startup;
    private readonly GlobalHotkeyService? _hotkeys;
    private readonly Action _onSettingsChanged;
    private bool _loading = true;

    public SettingsWindow(
        SettingsService settings,
        LineController controller,
        StartupService startup,
        GlobalHotkeyService? hotkeys,
        Action onSettingsChanged)
    {
        _settings = settings;
        _controller = controller;
        _startup = startup;
        _hotkeys = hotkeys;
        _onSettingsChanged = onSettingsChanged;
        InitializeComponent();

        // A compact macOS-style panel, scaled down to leave most of the desktop visible.
        var area = SystemParameters.WorkArea;
        Width = 370;
        Height = Math.Max(500, Math.Min(760, area.Height - 24));
        Shell.LayoutTransform = new ScaleTransform(0.83, 0.83);
        Left = area.Left + 10;
        Top = area.Top + 12;

        var current = settings.Current;
        TopEdgeCheck.IsChecked = current.OpensFromTopEdge;
        PeekCheck.IsChecked = current.PeeksAtNew;
        HoverMagnifyCheck.IsChecked = current.HoverMagnify;
        ScreenshotsEnabledCheck.IsChecked = current.ScreenshotsEnabled;
        AutoCopyCheck.IsChecked = current.AutoCopyScreenshots;
        ClipboardImagesCheck.IsChecked = current.ClipboardImages;
        ClipboardTextCheck.IsChecked = current.ClipboardText;
        ClipboardLinksCheck.IsChecked = current.ClipboardLinks;
        StartupCheck.IsChecked = _startup.IsEnabled();
        SizeSmallRadio.IsChecked = current.Size == "small";
        SizeMediumRadio.IsChecked = current.Size == "medium";
        SizeLargeRadio.IsChecked = current.Size == "large";
        KeepFitRadio.IsChecked = current.KeepOnLine == 0;
        Keep25Radio.IsChecked = current.KeepOnLine == 25;
        Keep50Radio.IsChecked = current.KeepOnLine == 50;
        Keep100Radio.IsChecked = current.KeepOnLine == 100;
        _loading = false;

        DataPathText.Text = controller.DataDirectory;
        DataPathText.ToolTip = controller.DataDirectory;
        UpdateScreenshotPath();
        UpdateOcrText();
        UpdateHotkeyText();
        UpdateStorageState();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // DragMove can fail if the button was already released.
        }
    }

    private void Preview_MouseEnter(object sender, MouseEventArgs e)
    {
    }

    private void Preview_MouseLeave(object sender, MouseEventArgs e)
    {
    }

    private void UpdateOcrText()
    {
        if (_controller.IsOcrAvailable)
        {
            OcrStatusText.Text = "已就绪：" + _controller.OcrLanguageSummary + "。";
            if (_controller.InstalledOcrLanguages.Count > 0)
            {
                OcrStatusText.Text += "已安装识别语言：" + string.Join("、", _controller.InstalledOcrLanguages) + "。";
            }

            OcrStatusText.Foreground = new SolidColorBrush(Color.FromRgb(40, 117, 94));
        }
        else
        {
            OcrStatusText.Text = "当前没有可用的 OCR 语言：文本与链接仍可搜索，但截图中的文字不会被识别。";
            OcrStatusText.Foreground = new SolidColorBrush(Color.FromRgb(170, 91, 45));
        }
    }

    private void UpdateHotkeyText()
    {
        ToggleHotkeyText.Text = FormatHotkey(_settings.Current.ToggleLineHotkey);
        ScreenshotHotkeyText.Text = FormatHotkey(_settings.Current.ScreenshotHotkey);
        SearchHotkeyText.Text = FormatHotkey(_settings.Current.SearchHotkey);
        if (_hotkeys is null)
        {
            HotkeyStatusText.Text = "快捷键服务未初始化，可从托盘菜单或晾衣绳上的按钮操作。";
            HotkeyStatusText.Foreground = new SolidColorBrush(Color.FromRgb(170, 91, 45));
            ToggleHotkeyText.Foreground = ScreenshotHotkeyText.Foreground = SearchHotkeyText.Foreground =
                new SolidColorBrush(Color.FromRgb(104, 121, 117));
            return;
        }

        ToggleHotkeyText.Foreground = HotkeyBrush(GlobalHotkey.ToggleLine);
        ScreenshotHotkeyText.Foreground = HotkeyBrush(GlobalHotkey.Screenshot);
        SearchHotkeyText.Foreground = HotkeyBrush(GlobalHotkey.Search);
        var status = _hotkeys.DescribeRegistration();
        HotkeyStatusText.Text = status;
        HotkeyStatusText.Foreground = new SolidColorBrush(status.StartsWith("全局快捷键均已生效", StringComparison.Ordinal)
            ? Color.FromRgb(40, 117, 94)
            : Color.FromRgb(170, 91, 45));
    }

    private static string FormatHotkey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "未设置";
        }

        return HotkeyGesture.TryParse(text, out var gesture) ? gesture.ToDisplayString() : text;
    }

    private Brush HotkeyBrush(GlobalHotkey action)
    {
        if (_hotkeys is null || _hotkeys.GetGesture(action) is null)
        {
            return new SolidColorBrush(Color.FromRgb(104, 121, 117));
        }

        return new SolidColorBrush(_hotkeys.IsRegistered(action)
            ? Color.FromRgb(40, 117, 94)
            : Color.FromRgb(170, 91, 45));
    }

    private void HotkeyChange_Click(object sender, RoutedEventArgs e)
    {
        if (_hotkeys is null)
        {
            return;
        }

        var tag = (sender as FrameworkElement)?.Tag as string;
        var action = tag switch
        {
            "ToggleLine" => GlobalHotkey.ToggleLine,
            "Screenshot" => GlobalHotkey.Screenshot,
            _ => GlobalHotkey.Search,
        };
        var label = tag switch
        {
            "ToggleLine" => "显示 / 隐藏晾衣绳",
            "Screenshot" => "区域截图",
            _ => "打开搜索",
        };
        var current = tag switch
        {
            "ToggleLine" => _settings.Current.ToggleLineHotkey,
            "Screenshot" => _settings.Current.ScreenshotHotkey,
            _ => _settings.Current.SearchHotkey,
        };

        var recorder = new HotkeyRecorderWindow(label, current) { Owner = this };
        if (recorder.ShowDialog() != true)
        {
            return;
        }

        var gesture = recorder.ClearRequested ? null : recorder.Result;
        if (!_hotkeys.TryRebind(action, gesture, out var error))
        {
            MessageBox.Show(this, error, "更改快捷键", MessageBoxButton.OK, MessageBoxImage.Information);
            UpdateHotkeyText();
            return;
        }

        var text = gesture?.ToDisplayString() ?? "";
        _settings.Update(settings =>
        {
            switch (action)
            {
                case GlobalHotkey.ToggleLine:
                    settings.ToggleLineHotkey = text;
                    break;
                case GlobalHotkey.Screenshot:
                    settings.ScreenshotHotkey = text;
                    break;
                default:
                    settings.SearchHotkey = text;
                    break;
            }
        });
        UpdateHotkeyText();
        _onSettingsChanged();
    }

    private void UpdateStorageState()
    {
        ClearButton.IsEnabled = _controller.Items.Count > 0;
    }

    private void TopEdge_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var value = TopEdgeCheck.IsChecked == true;
        _settings.Update(settings => settings.OpensFromTopEdge = value);
        _onSettingsChanged();
    }

    private void Peek_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var value = PeekCheck.IsChecked == true;
        _settings.Update(settings => settings.PeeksAtNew = value);
        _onSettingsChanged();
    }

    private void SizeRadio_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var size = SizeSmallRadio.IsChecked == true ? "small" : SizeLargeRadio.IsChecked == true ? "large" : "medium";
        _settings.Update(settings => settings.Size = size);
        _onSettingsChanged();
    }

    private void KeepRadio_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var keep = Keep25Radio.IsChecked == true ? 25 : Keep50Radio.IsChecked == true ? 50
            : Keep100Radio.IsChecked == true ? 100 : 0;
        _settings.Update(settings => settings.KeepOnLine = keep);
        _onSettingsChanged();
        UpdateStorageState();
    }

    private void HoverMagnify_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var value = HoverMagnifyCheck.IsChecked == true;
        _settings.Update(settings => settings.HoverMagnify = value);
        _onSettingsChanged();
    }

    private void Screenshots_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var value = ScreenshotsEnabledCheck.IsChecked == true;
        _settings.Update(settings => settings.ScreenshotsEnabled = value);
        _onSettingsChanged();
    }

    private void AutoCopy_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var value = AutoCopyCheck.IsChecked == true;
        _settings.Update(settings => settings.AutoCopyScreenshots = value);
        _onSettingsChanged();
    }

    private void ClipboardKind_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not CheckBox changed) return;
        var value = changed.IsChecked == true;
        _settings.Update(settings =>
        {
            if (ReferenceEquals(changed, ClipboardImagesCheck)) settings.ClipboardImages = value;
            else if (ReferenceEquals(changed, ClipboardTextCheck)) settings.ClipboardText = value;
            else settings.ClipboardLinks = value;
        });
        _onSettingsChanged();
    }

    private void Startup_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var wanted = StartupCheck.IsChecked == true;
        if (!_startup.SetEnabled(wanted))
        {
            _loading = true;
            StartupCheck.IsChecked = _startup.IsEnabled();
            _loading = false;
            MessageBox.Show(this, "无法更改开机自启。请确认当前用户有写入启动项的权限；便携版可直接把程序快捷方式放进启动文件夹。",
                "LiangYiLiang", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void LanguageSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open Windows language settings.", ex);
        }
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_controller.DataDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the data folder.", ex);
        }
    }

    private void UpdateScreenshotPath()
    {
        var path = _controller.ScreenshotDirectory;
        ScreenshotPathText.Text = path;
        ScreenshotPathText.ToolTip = path;
    }

    private void OpenScreenshotFolder_Click(object sender, RoutedEventArgs e)
    {
        var path = _controller.ScreenshotDirectory;
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the screenshot folder.", ex);
            MessageBox.Show(this, "无法打开截图保存文件夹：\n" + path + "\n\n" + ex.Message,
                "截图保存文件夹", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ChangeScreenshotFolder_Click(object sender, RoutedEventArgs e)
    {
        var current = _controller.ScreenshotDirectory;
        var initial = current;
        if (!Directory.Exists(initial))
        {
            try
            {
                Directory.CreateDirectory(initial);
            }
            catch (Exception)
            {
                initial = _controller.DataDirectory;
            }
        }

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择截图保存文件夹",
            Multiselect = false,
            InitialDirectory = initial,
        };
        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return;
        }

        if (!ScreenshotFolderRules.TryNormalize(dialog.FolderName, _controller.DataDirectory, out var wanted, out var error))
        {
            MessageBox.Show(this, error, "更改截图保存文件夹", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (string.Equals(wanted, current, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_controller.ScreenshotCount > 0)
        {
            var answer = MessageBox.Show(this,
                $"已有 {_controller.ScreenshotCount} 张截图。要把它们一起搬到新文件夹吗？\n\n" +
                "“是”：一起搬过去，更新晾衣绳上的图片位置\n" +
                "“否”：只改以后截图的保存位置，已有截图留在原文件夹\n" +
                "“取消”：不修改",
                "更改截图保存文件夹", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (answer == MessageBoxResult.Cancel)
            {
                return;
            }

            if (answer == MessageBoxResult.Yes)
            {
                try
                {
                    _controller.MoveScreenshotsTo(wanted, out var failed);
                    if (failed > 0)
                    {
                        MessageBox.Show(this,
                            $"有 {failed} 张截图没能搬过去，它们仍在原位置。其他截图和以后的新截图会使用新文件夹。",
                            "更改截图保存文件夹", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Error("Could not move existing screenshots.", ex);
                    MessageBox.Show(this, "搬移已有截图时出错，已有截图仍在原位置。\n" + ex.Message,
                        "更改截图保存文件夹", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        var defaultFolder = Path.Combine(_controller.DataDirectory, "Images");
        var stored = string.Equals(wanted, defaultFolder, StringComparison.OrdinalIgnoreCase) ? "" : wanted;
        _settings.Update(settings => settings.ScreenshotFolder = stored);
        _onSettingsChanged();
        UpdateScreenshotPath();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_controller.Items.Count == 0)
        {
            return;
        }

        var result = MessageBox.Show(this,
            $"确定取下晾衣绳上的全部 {_controller.Items.Count} 项吗？\n\n由 LiangYiLiang 保存的图片会移到回收站，文本和链接记录会被删除。",
            "清空晾衣绳", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        _controller.Clear();
        UpdateStorageState();
        _onSettingsChanged();
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var about = new AboutWindow { Owner = this };
        about.ShowDialog();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
