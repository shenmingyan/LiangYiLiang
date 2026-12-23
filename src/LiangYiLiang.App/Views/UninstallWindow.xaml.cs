using System;
using System.Windows;
using LiangYiLiang.Setup;

namespace LiangYiLiang.App.Views;

/// <summary>Shown by `LiangYiLiang.exe --uninstall`, also used by the Start Menu uninstall shortcut.</summary>
public partial class UninstallWindow : Window
{
    private readonly string _installDirectory;
    private readonly string _dataDirectory;
    private readonly UninstallerService _service;
    private bool _busy;
    private bool _removeData;

    public UninstallWindow(string installDirectory, InstallManifest manifest, string dataDirectory, UninstallerService service)
    {
        _installDirectory = installDirectory;
        _dataDirectory = dataDirectory;
        _service = service;
        InitializeComponent();
        InstallPathText.Text = installDirectory;
        DataPathText.Text = "记录和图片的位置：" + dataDirectory;
        Loaded += (_, _) => Activate();
        Closed += (_, _) =>
        {
            if (UninstallSucceeded)
            {
                UninstallerService.ScheduleCleanup(_installDirectory, _removeData, _dataDirectory);
            }
        };
    }

    public bool UninstallSucceeded { get; private set; }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            Close();
        }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        ErrorText.Visibility = Visibility.Collapsed;
        ConfirmPanel.Visibility = Visibility.Collapsed;
        ConfirmButtons.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        // Let the progress state paint before the short cleanup work starts.
        Dispatcher.BeginInvoke(new Action(RunUninstall), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void RunUninstall()
    {
        var removeData = RemoveDataCheck.IsChecked == true;
        _removeData = removeData;
        var result = _service.Uninstall(_installDirectory, new UninstallOptions
        {
            RemoveData = removeData,
            DataDirectory = _dataDirectory,
            ScheduleFolderRemoval = false,
        });
        _busy = false;
        if (!result.Success)
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
            ConfirmPanel.Visibility = Visibility.Visible;
            ConfirmButtons.Visibility = Visibility.Visible;
            ErrorText.Text = result.Message;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        UninstallSucceeded = true;
        ProgressPanel.Visibility = Visibility.Collapsed;
        DonePanel.Visibility = Visibility.Visible;
        DoneButtons.Visibility = Visibility.Visible;
        DoneText.Text = removeData
            ? "LiangYiLiang 已从这台电脑移除，记录和图片也已删除。"
            : "LiangYiLiang 已从这台电脑移除，记录和图片已保留在：\n" + _dataDirectory
              + "\n以后重新安装 LiangYiLiang，还能接着用。";
        if (result.Warnings.Count > 0)
        {
            DoneWarningText.Text = string.Join("\n", result.Warnings);
            DoneWarningText.Visibility = Visibility.Visible;
        }
    }

    private void CloseDone_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
