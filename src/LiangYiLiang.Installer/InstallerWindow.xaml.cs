using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LiangYiLiang.Setup;

namespace LiangYiLiang.Installer;

public partial class InstallerWindow : Window
{
    private readonly InstallerArguments _arguments;
    private readonly SetupEnvironment _environment;
    private readonly InstallerService _installer;
    private bool _busy;
    private string? _installedDirectory;
    private IReadOnlyList<string> _warnings = [];

    public InstallerWindow(InstallerArguments arguments)
    {
        _arguments = arguments;
        _environment = SetupEnvironment.Resolve();
        _installer = new InstallerService(_environment);
        InitializeComponent();

        var existing = FindExistingInstall();
        var initialPath = arguments.InstallDirectorySpecified
            ? arguments.InstallDirectory
            : existing.Manifest is not null && existing.Directory is not null
                ? existing.Directory
                : _environment.DefaultInstallDirectory;
        PathBox.Text = initialPath;
        DesktopCheck.IsChecked = existing.Manifest?.DesktopShortcut ?? arguments.DesktopShortcut;
        StartupCheck.IsChecked = existing.Manifest?.AutoStart ?? arguments.AutoStart;
        if (existing.Manifest is not null && existing.Directory is not null)
        {
            ExistingNoticeText.Text = $"检测到已安装的 LiangYiLiang {existing.Manifest.Version}。继续安装会更新程序，并保留您的记录和图片。";
            ExistingNotice.Visibility = Visibility.Visible;
        }

        Loaded += (_, _) =>
        {
            Activate();
            PathBox.Focus();
            PathBox.SelectAll();
        };
        Closing += OnClosing;
    }

    private (string? Directory, InstallManifest? Manifest) FindExistingInstall()
    {
        var registry = new SetupRegistryStore(_environment);
        var candidates = new List<string?>
        {
            registry.TryReadInstalledLocation(),
            _environment.DefaultInstallDirectory,
        };
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            try
            {
                var directory = UninstallerService.NormalizeDirectory(candidate);
                if (UninstallerService.TryLoadManifest(directory, out var manifest, out _) && manifest is not null)
                {
                    return (directory, manifest);
                }
            }
            catch (Exception)
            {
                // An old or unrelated entry is ignored; the user can still choose a new folder.
            }
        }

        return (null, null);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择 LiangYiLiang 的安装位置",
            Multiselect = false,
        };
        try
        {
            if (Directory.Exists(PathBox.Text))
            {
                dialog.InitialDirectory = Path.GetFullPath(PathBox.Text);
            }
        }
        catch (Exception)
        {
            // The current text may be a partially typed path; start in the default folder.
            dialog.InitialDirectory = _environment.DefaultInstallDirectory;
        }

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            PathBox.Text = dialog.FolderName;
            ShowError("");
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetInputsEnabled(bool enabled)
    {
        PathBox.IsEnabled = enabled;
        BrowseButton.IsEnabled = enabled;
        DesktopCheck.IsEnabled = enabled;
        StartupCheck.IsEnabled = enabled;
        InstallBtn.IsEnabled = enabled;
        CancelButton.IsEnabled = enabled;
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (!InstallerService.TryValidateInstallDirectory(PathBox.Text, _environment, out var directory, out var validationError))
        {
            ShowError(validationError);
            return;
        }

        ShowError("");
        var options = new InstallOptions
        {
            InstallDirectory = directory,
            DesktopShortcut = DesktopCheck.IsChecked == true,
            AutoStart = StartupCheck.IsChecked == true,
            Silent = false,
        };

        _busy = true;
        SetInputsEnabled(false);
        InstallPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        InstallProgress.Value = 0;
        ProgressText.Text = "正在准备安装文件夹…";
        InstallButtons.Visibility = Visibility.Collapsed;
        await Dispatcher.Yield(DispatcherPriority.Render);

        SetupResult result;
        try
        {
            using var payload = PayloadProvider.OpenPayload();
            var progress = new Progress<int>(OnProgress);
            result = await Task.Run(() => _installer.Install(payload, options, progress));
        }
        catch (Exception ex)
        {
            result = new SetupResult(false, "安装没有完成：" + ex.Message, []);
        }

        _busy = false;
        if (result.Success)
        {
            ShowDone(result);
        }
        else
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
            InstallPanel.Visibility = Visibility.Visible;
            InstallButtons.Visibility = Visibility.Visible;
            SetInputsEnabled(true);
            ShowError(result.Message);
            InstallBtn.Focus();
        }
    }

    private void OnProgress(int value)
    {
        InstallProgress.Value = Math.Clamp(value, 0, 100);
        ProgressText.Text = value switch
        {
            < 5 => "正在准备安装文件夹…",
            < 88 => "正在复制程序文件…",
            < 100 => "正在创建快捷方式…",
            _ => "马上就好…",
        };
    }

    private void ShowDone(SetupResult result)
    {
        _installedDirectory = result.InstallDirectory;
        _warnings = result.Warnings;
        ProgressPanel.Visibility = Visibility.Collapsed;
        DonePanel.Visibility = Visibility.Visible;
        InstallButtons.Visibility = Visibility.Collapsed;
        DoneButtons.Visibility = Visibility.Visible;
        DoneDirectoryText.Text = "已安装到：\n" + (result.InstallDirectory ?? "");
        if (_warnings.Count > 0)
        {
            DoneWarningText.Text = "有几点没有自动完成：\n• " + string.Join("\n• ", _warnings)
                + "\n程序仍可从上面的文件夹打开。";
            DoneWarningText.Visibility = Visibility.Visible;
        }
        else
        {
            DoneWarningText.Visibility = Visibility.Collapsed;
        }
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_installedDirectory))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(_installedDirectory, SetupConstants.ExeName))
            {
                UseShellExecute = true,
                WorkingDirectory = _installedDirectory,
            });
            Close();
        }
        catch (Exception ex)
        {
            DoneWarningText.Text = "没能自动打开 LiangYiLiang，请到下面的文件夹中双击 " + SetupConstants.ExeName + "。\n" + ex.Message;
            DoneWarningText.Visibility = Visibility.Visible;
        }
    }

    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            Close();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            Close();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
        }
    }
}
