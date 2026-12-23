using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace LiangYiLiang.App.Views;

/// <summary>
/// A macOS-style popup menu rendered by WPF: rounded translucent card, section
/// headings, teal check marks, shortcut hints, chevron sub-menus and hover
/// previews in the centre of the screen.
/// </summary>
public partial class TrayMenuWindow : Window
{
    private static readonly SolidColorBrush HoverBrush = Freeze(new SolidColorBrush(Color.FromRgb(235, 235, 250)));
    private static readonly SolidColorBrush CheckBrush = Freeze(new SolidColorBrush(Color.FromRgb(36, 101, 96)));
    private static readonly SolidColorBrush TextBrush = Freeze(new SolidColorBrush(Color.FromRgb(29, 32, 52)));
    private static readonly SolidColorBrush MutedBrush = Freeze(new SolidColorBrush(Color.FromRgb(137, 142, 164)));
    private static readonly SolidColorBrush ChevronBrush = Freeze(new SolidColorBrush(Color.FromRgb(103, 108, 133)));
    private static readonly SolidColorBrush SectionBrush = Freeze(new SolidColorBrush(Color.FromRgb(132, 135, 156)));
    private static readonly SolidColorBrush DangerBrush = Freeze(new SolidColorBrush(Color.FromRgb(163, 66, 59)));

    private IReadOnlyList<MacMenuEntry> _entries;
    private readonly bool _isSubmenu;
    private readonly TrayMenuWindow? _parent;
    private readonly TrayMenuWindow _root;
    private readonly Func<IReadOnlyList<MacMenuEntry>>? _entriesProvider;
    private double _screenScale = 1;
    private double _fontScale = 1;
    private double _horizontalScale = 0.84;
    private readonly DispatcherTimer _pointerTimer;
    private readonly DispatcherTimer _openSubmenuTimer;
    private readonly DispatcherTimer _activationTimer;
    private TrayMenuWindow? _submenu;
    private MacMenuEntry? _pendingSubmenu;
    private Border? _pendingSubmenuRow;
    private bool _closing;
    private bool _watchActivation;
    private bool _previewOnly;

    public TrayMenuWindow(IReadOnlyList<MacMenuEntry> entries,
        bool isSubmenu = false, TrayMenuWindow? parent = null,
        Func<IReadOnlyList<MacMenuEntry>>? entriesProvider = null)
    {
        InitializeComponent();
        _entries = entries;
        _isSubmenu = isSubmenu;
        _parent = parent;
        _root = parent?._root ?? this;
        _entriesProvider = entriesProvider;

        if (isSubmenu)
        {
            ShowActivated = false;
        }

        ApplyAdaptiveScale();

        BuildRows();
        _pointerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _pointerTimer.Tick += (_, _) => OnPointerTick();
        _openSubmenuTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _openSubmenuTimer.Tick += (_, _) =>
        {
            _openSubmenuTimer.Stop();
            if (_pendingSubmenu is not null && _pendingSubmenuRow is not null)
            {
                OpenSubmenu(_pendingSubmenu, _pendingSubmenuRow);
            }
        };
        _activationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _activationTimer.Tick += (_, _) =>
        {
            if (_watchActivation && !_root.IsAnyWindowActive())
            {
                _root.CloseTree();
            }
        };

        Loaded += OnLoaded;
        Activated += (_, _) =>
        {
            _root._watchActivation = true;
            if (!_root._activationTimer.IsEnabled) _root._activationTimer.Start();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _root.CloseTree();
            }
        };
        Closed += (_, _) => OnWindowClosed();
    }

    /// <summary>
    /// Adapt the menu container to the screen's DIP work area, while keeping text at a readable
    /// size. WPF already scales DIPs with Windows display scaling; the accessibility text-size
    /// factor is read separately so changing Windows' text size also changes menu text.
    /// </summary>
    private void ApplyAdaptiveScale()
    {
        var area = SystemParameters.WorkArea;
        _screenScale = Math.Clamp(Math.Min(area.Width / 1707.0, area.Height / 1067.0), 0.84, 1.15);
        _fontScale = ReadWindowsTextScale();
        _horizontalScale = 0.84 * _screenScale * Math.Max(1.0, _fontScale * 0.9);
        Width = (_isSubmenu ? 310 : 340) * _horizontalScale;
        ItemsHost.Width = (_isSubmenu ? 272 : 304) * _horizontalScale;
    }

    private static double ReadWindowsTextScale()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            if (key?.GetValue("TextScaleFactor") is int value && value >= 100)
            {
                return Math.Clamp(value / 100.0, 1.0, 1.6);
            }
        }
        catch (Exception)
        {
            // Missing/blocked accessibility settings fall back to normal 100% text size.
        }

        return 1.0;
    }

    private void ReloadEntries()
    {
        if (_entriesProvider is null)
        {
            return;
        }

        _entries = _entriesProvider();
        ItemsHost.Children.Clear();
        BuildRows();
        UpdateLayout();
    }

    private void AfterPersistentAction()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closing)
            {
                return;
            }

            _openSubmenuTimer.Stop();
            CloseSubmenu();
            ReloadEntries();
            Activate();
            Focus();
            Keyboard.Focus(this);
            _watchActivation = true;
            if (!_activationTimer.IsEnabled)
            {
                _activationTimer.Start();
            }
        }), DispatcherPriority.Input);
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>Used by the release preview renderer: build the visual without a live pointer loop.</summary>
    public static TrayMenuWindow CreatePreview(IReadOnlyList<MacMenuEntry> entries)
    {
        var window = new TrayMenuWindow(entries)
        {
            ShowActivated = false,
            _previewOnly = true,
        };
        window._pointerTimer.Stop();
        window._activationTimer.Stop();
        return window;
    }

    private void BuildRows()
    {
        foreach (var entry in _entries)
        {
            ItemsHost.Children.Add(entry.IsDivider ? BuildDivider() : entry.IsHeader ? BuildHeader(entry) : BuildRow(entry));
        }
    }

    private FrameworkElement BuildDivider()
    {
        return new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Color.FromRgb(231, 231, 241)),
            Margin = new Thickness(6 * _screenScale, 4 * _screenScale, 6 * _screenScale, 4 * _screenScale),
            SnapsToDevicePixels = true,
        };
    }

    private FrameworkElement BuildHeader(MacMenuEntry entry)
    {
        return new TextBlock
        {
            Text = entry.Text,
            FontFamily = (FontFamily)Application.Current.FindResource("UiFont"),
            FontSize = 10.5 * _fontScale,
            Foreground = SectionBrush,
            Margin = new Thickness(10 * _screenScale, 7 * _screenScale, 8 * _screenScale, 2 * _screenScale),
        };
    }

    private FrameworkElement BuildRow(MacMenuEntry entry)
    {
        var row = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7 * _fontScale, 0, 7 * _fontScale, 0),
            Height = 28 * _screenScale * _fontScale,
            Background = Brushes.Transparent,
            Cursor = entry.IsEnabled ? Cursors.Hand : Cursors.Arrow,
            Opacity = entry.IsEnabled ? 1 : 0.42,
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18 * _fontScale) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16 * _fontScale) });

        var check = new TextBlock
        {
            Text = "\uE73E",
            FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
            FontSize = 10.5 * _fontScale,
            Foreground = CheckBrush,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = entry.IsChecked == true ? Visibility.Visible : Visibility.Hidden,
        };
        Grid.SetColumn(check, 0);
        grid.Children.Add(check);

        var text = new TextBlock
        {
            Text = entry.Text,
            FontFamily = (FontFamily)Application.Current.FindResource("UiFont"),
            FontSize = 13 * _fontScale,
            Foreground = entry.IsDanger ? DangerBrush : TextBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var shortcut = new TextBlock
        {
            Text = entry.Shortcut ?? "",
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 11.5 * _fontScale,
            Foreground = MutedBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8 * _fontScale, 0, 0, 0),
            Visibility = string.IsNullOrWhiteSpace(entry.Shortcut) ? Visibility.Collapsed : Visibility.Visible,
        };
        Grid.SetColumn(shortcut, 2);
        grid.Children.Add(shortcut);

        var chevron = new TextBlock
        {
            Text = "\uE76C",
            FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
            FontSize = 8.5 * _fontScale,
            Foreground = ChevronBrush,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = entry.Items is { Count: > 0 } ? Visibility.Visible : Visibility.Hidden,
        };
        Grid.SetColumn(chevron, 3);
        grid.Children.Add(chevron);
        row.Child = grid;

        row.MouseEnter += (_, _) => OnRowEnter(entry, row);
        row.MouseLeave += (_, _) => OnRowLeave(entry, row);
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!entry.IsEnabled || _previewOnly)
            {
                return;
            }

            if (entry.Items is { Count: > 0 })
            {
                _openSubmenuTimer.Stop();
                OpenSubmenu(entry, row);
                return;
            }

            var action = entry.Invoke;
            if (entry.KeepMenuOpen && action is not null)
            {
                action();
                if (!_closing)
                {
                    _root.AfterPersistentAction();
                }

                return;
            }

            // Invoke after closing so dialogs opened by the action are not hidden underneath the menu.
            _root.CloseTree();
            action?.Invoke();
        };
        return row;
    }

    private void OnRowEnter(MacMenuEntry entry, Border row)
    {
        if (_previewOnly || !entry.IsEnabled)
        {
            return;
        }

        row.Background = HoverBrush;
        if (entry.Items is { Count: > 0 })
        {
            _openSubmenuTimer.Stop();
            _pendingSubmenu = entry;
            _pendingSubmenuRow = row;
            _openSubmenuTimer.Start();
            return;
        }

        CloseSubmenu();
    }

    private void OnRowLeave(MacMenuEntry entry, Border row)
    {
        row.Background = Brushes.Transparent;
    }

    private void OpenSubmenu(MacMenuEntry entry, Border row)
    {
        if (!entry.IsEnabled || entry.Items is not { Count: > 0 } || _previewOnly)
        {
            return;
        }

        if (_submenu is not null)
        {
            if (ReferenceEquals(_submenu._pendingParentEntry, entry) && _submenu.IsVisible)
            {
                return;
            }

            CloseSubmenu();
        }

        var child = new TrayMenuWindow(entry.Items, isSubmenu: true, parent: this)
        {
            _pendingParentEntry = entry,
        };
        _submenu = child;
        child.Show();
        child.PlaceBeside(row);
    }

    private MacMenuEntry? _pendingParentEntry;

    private void PlaceBeside(Border row)
    {
        try
        {
            UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(this);
            var rightEdge = row.PointToScreen(new Point(row.ActualWidth, 0));
            var leftEdge = row.PointToScreen(new Point(0, 0));
            var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
            var work = screen.WorkingArea;
            var workLeft = work.Left / dpi.DpiScaleX;
            var workRight = work.Right / dpi.DpiScaleX;
            var workTop = work.Top / dpi.DpiScaleY;
            var workBottom = work.Bottom / dpi.DpiScaleY;
            var left = rightEdge.X / dpi.DpiScaleX - 10;
            if (left + ActualWidth > workRight - 8)
            {
                left = leftEdge.X / dpi.DpiScaleX - ActualWidth + 10;
            }

            Left = Math.Max(workLeft + 8, Math.Min(left, workRight - ActualWidth - 8));
            Top = Math.Max(workTop + 8, Math.Min(leftEdge.Y / dpi.DpiScaleY - 10, workBottom - ActualHeight - 8));
        }
        catch (Exception)
        {
            // Keeping the default position is safe if the monitor layout is changing.
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_previewOnly)
        {
            return;
        }

        if (_isSubmenu)
        {
            return;
        }

        PlaceAtCursor();
        Activate();
        Focus();
        Keyboard.Focus(this);
        _pointerTimer.Start();
    }

    private void PlaceAtCursor()
    {
        try
        {
            UpdateLayout();
            var cursor = Forms.Cursor.Position;
            var screen = Forms.Screen.FromPoint(cursor);
            var dpi = VisualTreeHelper.GetDpi(this);
            var work = screen.WorkingArea;
            var workLeft = work.Left / dpi.DpiScaleX;
            var workTop = work.Top / dpi.DpiScaleY;
            var workRight = work.Right / dpi.DpiScaleX;
            var workBottom = work.Bottom / dpi.DpiScaleY;
            MaxHeight = Math.Max(360, workBottom - workTop - 24);
            var width = ActualWidth;
            var height = ActualHeight;
            var left = cursor.X / dpi.DpiScaleX - width / 2;
            var top = cursor.Y / dpi.DpiScaleY - height - 12;
            if (top < workTop + 8)
            {
                top = cursor.Y / dpi.DpiScaleY + 12;
            }

            Left = Math.Max(workLeft + 8, Math.Min(left, workRight - width - 8));
            Top = Math.Max(workTop + 8, Math.Min(top, workBottom - height - 8));
        }
        catch (Exception)
        {
            // Leave at the current position if the monitor is being reconfigured.
        }
    }

    private void OnPointerTick()
    {
        if (_closing)
        {
            return;
        }

        if (!IsCursorInsideChain())
        {
            CloseSubmenu();
        }
    }

    private bool IsCursorInsideChain()
    {
        if (IsCursorInside(this, Forms.Cursor.Position))
        {
            return true;
        }

        return _submenu is not null && _submenu.IsCursorInsideChain();
    }

    private static bool IsCursorInside(Window window, Drawing.Point cursor)
    {
        try
        {
            if (!window.IsVisible)
            {
                return false;
            }

            var topLeft = window.PointToScreen(new Point(0, 0));
            var bottomRight = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
            return cursor.X >= topLeft.X - 3 && cursor.X <= bottomRight.X + 3
                && cursor.Y >= topLeft.Y - 3 && cursor.Y <= bottomRight.Y + 3;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool IsAnyWindowActive()
    {
        if (IsActive)
        {
            return true;
        }

        return _submenu is not null && _submenu.IsAnyWindowActive();
    }

    private void CloseSubmenu()
    {
        _openSubmenuTimer.Stop();
        _pendingSubmenu = null;
        _pendingSubmenuRow = null;
        var child = _submenu;
        _submenu = null;
        if (child is not null)
        {
            child.CloseRecursive();
        }
    }

    public void CloseTree()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        CloseRecursive();
    }

    private void CloseRecursive()
    {
        _closing = true;
        _pointerTimer.Stop();
        _openSubmenuTimer.Stop();
        _activationTimer.Stop();
        var child = _submenu;
        _submenu = null;
        child?.CloseRecursive();
        if (IsVisible)
        {
            Close();
        }
    }

    private void OnWindowClosed()
    {
        _pointerTimer.Stop();
        _openSubmenuTimer.Stop();
        _activationTimer.Stop();
        if (_isSubmenu && _parent?._submenu == this)
        {
            _parent._submenu = null;
        }
    }
}
