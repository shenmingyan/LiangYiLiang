using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using LiangYiLiang.App.Interop;
using LiangYiLiang.Core;

namespace LiangYiLiang.App.Services;

public enum GlobalHotkey
{
    ToggleLine,
    Screenshot,
    Search,
}

/// <summary>Three system-wide shortcuts. They need no keyboard hook and no elevation.</summary>
public sealed class GlobalHotkeyService : IDisposable
{
    public const string ToggleDisplay = "Ctrl+Alt+T";
    public const string ScreenshotDisplay = "Ctrl+Alt+S";
    public const string SearchDisplay = "Ctrl+Alt+F";

    private sealed class Binding
    {
        public Binding(GlobalHotkey action, int id)
        {
            Action = action;
            Id = id;
        }

        public GlobalHotkey Action { get; }
        public int Id { get; }
        public HotkeyGesture? Gesture { get; set; }
        public bool Registered { get; set; }
    }

    private readonly IntPtr _hwnd;
    private readonly HwndSource? _source;
    private readonly Dictionary<GlobalHotkey, Binding> _bindings = new()
    {
        [GlobalHotkey.ToggleLine] = new Binding(GlobalHotkey.ToggleLine, 0x4C01),
        [GlobalHotkey.Screenshot] = new Binding(GlobalHotkey.Screenshot, 0x4C02),
        [GlobalHotkey.Search] = new Binding(GlobalHotkey.Search, 0x4C03),
    };
    private bool _disposed;

    public event Action<GlobalHotkey>? Pressed;

    public GlobalHotkeyService(Window window)
    {
        _hwnd = new WindowInteropHelper(window).Handle;
        if (_hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("The window handle must exist before registering hotkeys.");
        }

        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
    }

    /// <summary>Registers the shortcuts stored in settings. Empty strings mean "no shortcut".</summary>
    public bool Configure(AppSettings settings)
    {
        var allRegistered = true;
        foreach (var pair in _bindings)
        {
            var text = GetConfiguredText(settings, pair.Key);
            var binding = pair.Value;
            binding.Gesture = HotkeyGesture.Parse(text);
            binding.Registered = false;
            if (binding.Gesture is not { } gesture)
            {
                continue;
            }

            if (Register(binding, gesture))
            {
                AppLog.Info($"Hotkey {gesture.ToDisplayString()} registered for {binding.Action}.");
            }
            else
            {
                allRegistered = false;
                AppLog.Warn($"Hotkey {gesture.ToDisplayString()} could not be registered (another app may own it).");
            }
        }

        return allRegistered;
    }

    /// <summary>Changes one shortcut immediately. On failure the previous shortcut is restored.</summary>
    public bool TryRebind(GlobalHotkey action, HotkeyGesture? gesture, out string error)
    {
        error = "";
        if (_disposed)
        {
            error = "快捷键服务已经关闭，请重新打开 LiangYiLiang 后再试。";
            return false;
        }

        var binding = _bindings[action];
        if (gesture is null)
        {
            Unregister(binding);
            binding.Gesture = null;
            AppLog.Info($"Hotkey for {action} cleared.");
            return true;
        }

        var wanted = gesture.Value;
        var previous = binding.Gesture;
        var wasRegistered = binding.Registered;
        Unregister(binding);
        if (Register(binding, wanted))
        {
            binding.Gesture = wanted;
            AppLog.Info($"Hotkey {wanted.ToDisplayString()} registered for {action}.");
            return true;
        }

        error = $"“{wanted.ToDisplayString()}”已被 Windows 或其他程序占用，请换一个组合。";
        binding.Gesture = previous;
        if (previous is { } oldGesture && Register(binding, oldGesture))
        {
            AppLog.Info($"Hotkey {oldGesture.ToDisplayString()} restored for {action}.");
        }
        else if (previous is not null && wasRegistered)
        {
            AppLog.Warn($"Could not restore the previous hotkey for {action}.");
        }

        return false;
    }

    public bool IsRegistered(GlobalHotkey action) => _bindings[action].Registered;

    public HotkeyGesture? GetGesture(GlobalHotkey action) => _bindings[action].Gesture;

    public string DescribeRegistration()
    {
        var missing = new List<string>();
        foreach (var binding in _bindings.Values)
        {
            if (binding.Gesture is { } gesture && !binding.Registered)
            {
                missing.Add(gesture.ToDisplayString());
            }
        }

        if (missing.Count == 0)
        {
            return "全局快捷键均已生效；点击“更改…”可以设置为自己顺手的按键。";
        }

        return "被其他程序或 Windows 占用：" + string.Join("、", missing) + "。请点“更改…”换一个组合。";
    }

    private static string GetConfiguredText(AppSettings settings, GlobalHotkey action)
    {
        return action switch
        {
            GlobalHotkey.ToggleLine => settings.ToggleLineHotkey,
            GlobalHotkey.Screenshot => settings.ScreenshotHotkey,
            GlobalHotkey.Search => settings.SearchHotkey,
            _ => "",
        };
    }

    private bool Register(Binding binding, HotkeyGesture gesture)
    {
        var registered = NativeMethods.RegisterHotKey(
            _hwnd,
            binding.Id,
            (uint)gesture.Modifiers | NativeMethods.ModNoRepeat,
            (uint)gesture.VirtualKey);
        binding.Registered = registered;
        return registered;
    }

    private void Unregister(Binding binding)
    {
        if (binding.Registered)
        {
            NativeMethods.UnregisterHotKey(_hwnd, binding.Id);
        }

        binding.Registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WmHotkey)
        {
            var id = wParam.ToInt32();
            foreach (var binding in _bindings.Values)
            {
                if (binding.Id == id)
                {
                    handled = true;
                    if (binding.Registered)
                    {
                        Pressed?.Invoke(binding.Action);
                    }

                    break;
                }
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source?.RemoveHook(WndProc);
        foreach (var binding in _bindings.Values)
        {
            Unregister(binding);
        }
    }
}
