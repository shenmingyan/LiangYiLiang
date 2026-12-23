using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using LiangYiLiang.App.Services;

namespace LiangYiLiang.App.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
    }

    private void License_Click(object sender, RoutedEventArgs e)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "LICENSE.txt");
        if (!File.Exists(path))
        {
            path = Path.Combine(AppContext.BaseDirectory, "LICENSE");
        }

        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            else
            {
                MessageBox.Show(this, "随程序附带的 LICENSE.txt 未找到。完整许可证见项目根目录 LICENSE。", "LiangYiLiang",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the license.", ex);
        }
    }

    private void Project_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/alejandrobujan/tendedero") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the original project page.", ex);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
