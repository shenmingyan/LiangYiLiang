using System;
using System.Windows;
using System.Windows.Input;
using LiangYiLiang.Core;

namespace LiangYiLiang.App.Views;

/// <summary>Captures a key combination for a global shortcut.</summary>
public partial class HotkeyRecorderWindow : Window
{
    public HotkeyRecorderWindow(string actionName, string? currentText)
    {
        InitializeComponent();
        ActionText.Text = "设置“" + actionName + "”的快捷键";
        CurrentText.Text = string.IsNullOrWhiteSpace(currentText)
            ? "当前：未设置"
            : "当前：" + currentText;
        ClearButton.IsEnabled = !string.IsNullOrWhiteSpace(currentText);
        Loaded += (_, _) =>
        {
            Activate();
            Focus();
            Keyboard.Focus(this);
        };
    }

    /// <summary>Null together with <see cref="ClearRequested"/> means "remove the shortcut".</summary>
    public HotkeyGesture? Result { get; private set; }

    public bool ClearRequested { get; private set; }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (IsModifierKey(key) || key == Key.None || key == Key.DeadCharProcessed || key == Key.ImeProcessed)
        {
            return;
        }

        e.Handled = true;
        var modifiers = ToHotkeyModifiers(Keyboard.Modifiers);
        if (key == Key.Escape && modifiers == HotkeyModifiers.None)
        {
            DialogResult = false;
            Close();
            return;
        }

        if (key is Key.Delete or Key.Back && modifiers == HotkeyModifiers.None)
        {
            ClearRequested = true;
            Result = null;
            DialogResult = true;
            Close();
            return;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (HotkeyGesture.TryCreate(virtualKey, modifiers, out var gesture, out var error))
        {
            Result = gesture;
            ClearRequested = false;
            DialogResult = true;
            Close();
            return;
        }

        PreviewText.Text = "请再按一次";
        CurrentText.Text = error;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Result = null;
        ClearRequested = true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static bool IsModifierKey(Key key)
    {
        return key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
    }

    private static HotkeyModifiers ToHotkeyModifiers(ModifierKeys modifiers)
    {
        var result = HotkeyModifiers.None;
        if ((modifiers & ModifierKeys.Control) != 0) result |= HotkeyModifiers.Control;
        if ((modifiers & ModifierKeys.Alt) != 0) result |= HotkeyModifiers.Alt;
        if ((modifiers & ModifierKeys.Shift) != 0) result |= HotkeyModifiers.Shift;
        if ((modifiers & ModifierKeys.Windows) != 0) result |= HotkeyModifiers.Windows;
        return result;
    }
}
