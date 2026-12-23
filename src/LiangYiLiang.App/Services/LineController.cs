using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiangYiLiang.Core;

namespace LiangYiLiang.App.Services;

/// <summary>
/// Owns the ordered line, its persistence and every action on one item. All
/// members are used from the WPF dispatcher thread.
/// </summary>
public sealed class LineController
{
    private readonly AppPaths _paths;
    private readonly LineStore _store;
    private readonly SettingsService _settings;
    private readonly IFileDisposer _disposer;
    private readonly OcrService? _ocr;
    private readonly Dispatcher _dispatcher;
    private readonly List<LineItem> _items = [];
    private readonly Dictionary<string, int> _ocrGeneration = new();
    private int _visibleCount = 8;

    public LineController(
        AppPaths paths,
        LineStore store,
        SettingsService settings,
        IFileDisposer disposer,
        OcrService? ocr = null)
    {
        _paths = paths;
        _store = store;
        _settings = settings;
        _disposer = disposer;
        _ocr = ocr;
        _dispatcher = Dispatcher.CurrentDispatcher;
    }

    /// <summary>Raised whenever the list or any item's searchable content changes.</summary>
    public event Action? ItemsChanged;

    /// <summary>Raised after a new item has been added (not on restore).</summary>
    public event Action<LineItem>? ItemAdded;

    /// <summary>bool is true when the card's image must be reloaded.</summary>
    public event Action<LineItem, bool>? ItemUpdated;

    public event Action<LineItem>? ItemCopied;

    /// <summary>Short, user-safe failure messages for the tray balloon.</summary>
    public event Action<string>? UserNotification;

    /// <summary>Set by the app so the clipboard watcher ignores the copy we just made.</summary>
    public Action? OnSelfCopied { get; set; }

    public IReadOnlyList<LineItem> Items => _items;

    public AppSettings Settings => _settings.Current;

    public int VisibleCount => _visibleCount;

    public int Capacity => CapacityRules.ItemLimit(_visibleCount, Settings.KeepOnLine);

    public bool IsOcrAvailable => _ocr?.IsAvailable == true;

    public string OcrLanguageSummary => _ocr?.LanguageSummary ?? "未安装可用的 Windows OCR 语言";

    public IReadOnlyList<string> InstalledOcrLanguages => _ocr?.InstalledLanguages ?? [];

    public string DataDirectory => _paths.DataDirectory;

    public string DragCacheDirectory => _paths.DragCacheDirectory;

    /// <summary>The visible, user-changeable folder where new screenshots are written.</summary>
    public string ScreenshotDirectory =>
        string.IsNullOrWhiteSpace(Settings.ScreenshotFolder) ? _paths.ImagesDirectory : Settings.ScreenshotFolder;

    public int ScreenshotCount => _items.Count(item => item.Kind == ItemKind.Screenshot);

    // MARK: Loading and capacity

    public void Load()
    {
        _items.Clear();
        _ocrGeneration.Clear();
        var dirty = false;
        foreach (var item in _store.Load())
        {
            if (item.IsImage)
            {
                var path = GetImagePath(item);
                if (path is null || !File.Exists(path))
                {
                    dirty = true;
                    continue;
                }

                if (item.OcrState == OcrState.Pending && _ocr?.IsAvailable != true)
                {
                    item.OcrState = OcrState.Unavailable;
                    dirty = true;
                }
                else if (item.OcrState == OcrState.Pending)
                {
                    item.OcrText = null;
                }

                _items.Add(item);
                continue;
            }

            if (item.Kind is not (ItemKind.Text or ItemKind.Link) || string.IsNullOrWhiteSpace(item.Text))
            {
                dirty = true;
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.ContentHash))
            {
                item.ContentHash = ContentHash.ForText(item.Kind, item.Text);
            }

            _items.Add(item);
        }

        if (dirty)
        {
            SaveItems();
        }
    }

    public void ResumePendingOcr()
    {
        var images = _items.Where(item => item.IsImage).ToList();
        if (!images.Any(item => item.OcrState == OcrState.Pending))
        {
            // Do not initialize the OCR engine just to find out there is nothing to recognize.
            return;
        }

        var changed = false;
        if (_ocr?.IsAvailable != true)
        {
            foreach (var item in images.Where(item => item.OcrState == OcrState.Pending))
            {
                item.OcrState = OcrState.Unavailable;
                changed = true;
            }
        }
        else
        {
            foreach (var item in images.Where(item => item.OcrState == OcrState.Pending))
            {
                ScheduleOcr(item, reset: false);
            }
        }

        if (changed)
        {
            SaveItems();
            ItemsChanged?.Invoke();
        }
    }

    /// <summary>Called by the line window whenever it lands on a screen or the size changes.</summary>
    public void SetVisibleCount(int visible)
    {
        var clamped = Math.Clamp(visible, 3, 12);
        if (clamped == _visibleCount)
        {
            return;
        }

        _visibleCount = clamped;
        if (TrimToCapacity())
        {
            SaveItems();
            ItemsChanged?.Invoke();
        }
    }

    /// <summary>Applies a changed "Keep on line" preference immediately.</summary>
    public void SettingsChanged()
    {
        SettingsRules.Normalize(Settings, _paths.DataDirectory);
        if (TrimToCapacity())
        {
            SaveItems();
        }

        ItemsChanged?.Invoke();
    }

    private bool TrimToCapacity()
    {
        var removed = false;
        while (_items.Count > Capacity)
        {
            var oldest = _items[0];
            _items.RemoveAt(0);
            _ocrGeneration.Remove(oldest.Id);
            DisposeStorage(oldest);
            removed = true;
        }

        return removed;
    }

    // MARK: Adding

    public LineItem? AddTextOrLink(string? raw)
    {
        if (!ClipboardClassifier.TryClassify(raw, out var classification))
        {
            return null;
        }

        var hash = ContentHash.ForText(classification.Kind, classification.Text);
        if (_items.Any(item => item.ContentHash == hash && item.Kind == classification.Kind))
        {
            return null;
        }

        var item = new LineItem
        {
            Kind = classification.Kind,
            Text = classification.Text,
            ContentHash = hash,
            CreatedAt = DateTimeOffset.Now,
            TiltDegrees = NextTilt(),
            OcrState = OcrState.NotApplicable,
        };
        _items.Add(item);
        TrimToCapacity();
        SaveItems();
        ItemsChanged?.Invoke();
        ItemAdded?.Invoke(item);
        AppLog.Info($"Hung {item.Kind} ({item.Text?.Length ?? 0} chars).");
        return item;
    }

    public LineItem? AddImage(BitmapSource bitmap, ItemKind kind, bool dedupe)
    {
        if (kind is not (ItemKind.Screenshot or ItemKind.Image) || bitmap.PixelWidth <= 0 || bitmap.PixelHeight <= 0)
        {
            return null;
        }

        if ((long)bitmap.PixelWidth * bitmap.PixelHeight > ClipboardService.MaxPixels)
        {
            AppLog.Warn("Skipped an image that exceeded the pixel limit.");
            return null;
        }

        byte[] png;
        try
        {
            png = ImageCodec.EncodePng(bitmap);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not encode an image as PNG.", ex);
            UserNotification?.Invoke("这张图片无法读取，未能挂上晾衣绳。");
            return null;
        }

        var hash = ContentHash.ForBytes(kind, png);
        if (dedupe && _items.Any(item => item.IsImage && item.ContentHash == hash))
        {
            return null;
        }

        var prefix = kind == ItemKind.Screenshot ? "capture" : "clipboard";
        var fileName = $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..6]}.png";
        string relative;
        string fullPath;
        if (kind == ItemKind.Screenshot)
        {
            var directory = ScreenshotDirectory;
            try
            {
                Directory.CreateDirectory(directory);
                fullPath = Path.Combine(directory, fileName);
                relative = MakeStoredPath(fullPath);
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not prepare the screenshot folder.", ex);
                UserNotification?.Invoke("截图保存文件夹无法使用，请在设置里更改截图保存文件夹：" + directory);
                return null;
            }
        }
        else
        {
            relative = Path.Combine("Images", fileName);
            fullPath = _paths.Resolve(relative);
        }

        try
        {
            ImageCodec.SaveBytesAtomic(fullPath, png);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not save a captured image.", ex);
            UserNotification?.Invoke(kind == ItemKind.Screenshot
                ? "截图保存失败，请检查设置里的截图保存文件夹是否可以写入。"
                : "图片保存失败，未能挂上晾衣绳。");
            return null;
        }

        var item = new LineItem
        {
            Kind = kind,
            RelativePath = relative,
            OcrState = _ocr?.IsAvailable == true ? OcrState.Pending : OcrState.Unavailable,
            ContentHash = hash,
            CreatedAt = DateTimeOffset.Now,
            TiltDegrees = NextTilt(),
            PixelWidth = bitmap.PixelWidth,
            PixelHeight = bitmap.PixelHeight,
        };
        _items.Add(item);
        TrimToCapacity();
        SaveItems();
        ItemsChanged?.Invoke();
        ItemAdded?.Invoke(item);
        AppLog.Info($"Hung {kind}: {item.PixelWidth}x{item.PixelHeight}.");
        if (item.OcrState == OcrState.Pending)
        {
            ScheduleOcr(item, reset: false);
        }

        return item;
    }

    // MARK: OCR

    private void ScheduleOcr(LineItem item, bool reset)
    {
        if (_ocr is null || !_ocr.IsAvailable)
        {
            item.OcrState = OcrState.Unavailable;
            item.OcrText = null;
            return;
        }

        var path = GetImagePath(item);
        if (path is null || !File.Exists(path))
        {
            return;
        }

        if (reset)
        {
            item.OcrText = null;
            item.OcrState = OcrState.Pending;
            item.OcrLanguage = null;
        }

        var generation = (_ocrGeneration.TryGetValue(item.Id, out var previous) ? previous : 0) + 1;
        _ocrGeneration[item.Id] = generation;
        _ = RunOcrAsync(item.Id, generation, path);
    }

    private async Task RunOcrAsync(string id, int generation, string path)
    {
        OcrOutcome outcome;
        try
        {
            outcome = await _ocr!.RecognizeAsync(path).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Error("Unexpected OCR failure.", ex);
            outcome = new OcrOutcome(OcrState.Failed, null, null, ex.Message);
        }

        _ = _dispatcher.BeginInvoke(new Action(() => ApplyOcr(id, generation, outcome)));
    }

    private void ApplyOcr(string id, int generation, OcrOutcome outcome)
    {
        if (!_ocrGeneration.TryGetValue(id, out var current) || current != generation)
        {
            return;
        }

        var item = Find(id);
        if (item is null || !item.IsImage || outcome.State == OcrState.Pending)
        {
            return;
        }

        item.OcrState = outcome.State;
        item.OcrText = string.IsNullOrWhiteSpace(outcome.Text) ? null : outcome.Text;
        item.OcrLanguage = outcome.Language;
        SaveItems();
        ItemUpdated?.Invoke(item, false);
        ItemsChanged?.Invoke();
        AppLog.Info($"OCR finished: state={outcome.State}, chars={outcome.Text?.Length ?? 0}.");
    }

    // MARK: Actions on items

    public LineItem? Find(string id) => _items.FirstOrDefault(item => item.Id == id);

    public string? GetImagePath(LineItem item)
    {
        if (!item.IsImage || string.IsNullOrWhiteSpace(item.RelativePath))
        {
            return null;
        }

        try
        {
            if (Path.IsPathFullyQualified(item.RelativePath))
            {
                if (!string.Equals(Path.GetExtension(item.RelativePath), ".png", StringComparison.OrdinalIgnoreCase))
                {
                    AppLog.Warn("Ignored a non-PNG image path outside the data directory.");
                    return null;
                }

                return Path.GetFullPath(item.RelativePath);
            }

            return _paths.Resolve(item.RelativePath);
        }
        catch (Exception ex)
        {
            AppLog.Error("Ignored an image path outside the data directory.", ex);
            return null;
        }
    }

    /// <summary>
    /// Moves existing screenshots to a user-chosen folder and updates their
    /// stored paths. A failed file is left at its original location and keeps
    /// its original record. Returns the number of files moved.
    /// </summary>
    public int MoveScreenshotsTo(string destinationDirectory, out int failed)
    {
        failed = 0;
        var moved = 0;
        string destination;
        try
        {
            destination = Path.GetFullPath(destinationDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(destination);
        }
        catch (Exception ex)
        {
            failed = ScreenshotCount;
            AppLog.Error("Could not create the new screenshot folder.", ex);
            return 0;
        }

        foreach (var item in _items.Where(item => item.Kind == ItemKind.Screenshot).ToList())
        {
            var source = GetImagePath(item);
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            {
                continue;
            }

            if (string.Equals(Path.GetDirectoryName(source)?.TrimEnd(Path.DirectorySeparatorChar),
                    destination, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var baseName = Path.GetFileNameWithoutExtension(source);
            var extension = Path.GetExtension(source);
            var target = Path.Combine(destination, Path.GetFileName(source));
            var suffix = 1;
            while (File.Exists(target))
            {
                target = Path.Combine(destination, $"{baseName}-{suffix++}{extension}");
            }

            try
            {
                File.Copy(source, target, overwrite: false);
                item.RelativePath = MakeStoredPath(target);
                try
                {
                    File.Delete(source);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("Copied a screenshot to the new folder but could not delete the old file: " + ex.Message);
                }

                ItemUpdated?.Invoke(item, true);
                moved++;
            }
            catch (Exception ex)
            {
                failed++;
                AppLog.Error("Could not move a screenshot to the new folder.", ex);
            }
        }

        if (moved > 0)
        {
            SaveItems();
            ItemsChanged?.Invoke();
            AppLog.Info($"Moved {moved} screenshot(s) to the configured folder.");
        }

        return moved;
    }

    public bool CopyItem(string id)
    {
        var item = Find(id);
        if (item is null)
        {
            return false;
        }

        var data = new DataObject();
        data.SetData(ClipboardService.SelfCopyFormat, "1");

        if (item.IsImage)
        {
            var path = GetImagePath(item);
            if (path is null || !File.Exists(path))
            {
                UserNotification?.Invoke("图片文件已不在数据目录中。");
                return false;
            }

            try
            {
                var bytes = File.ReadAllBytes(path);
                var bitmap = ImageCodec.Decode(bytes);
                data.SetData("PNG", new MemoryStream(bytes));
                data.SetImage(bitmap);
                data.SetFileDropList(new StringCollection { path });
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not prepare an image for the clipboard.", ex);
                UserNotification?.Invoke("这张图片无法复制。");
                return false;
            }
        }
        else
        {
            data.SetText(item.Text ?? "");
        }

        if (!SetClipboardWithRetry(data))
        {
            UserNotification?.Invoke("剪贴板正被其他程序占用，请稍后再试。");
            return false;
        }

        OnSelfCopied?.Invoke();
        ItemCopied?.Invoke(item);
        return true;
    }

    private static bool SetClipboardWithRetry(DataObject data)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return true;
            }
            catch (ExternalException)
            {
                System.Threading.Thread.Sleep(35);
            }
        }

        AppLog.Warn("Clipboard stayed busy after six attempts.");
        return false;
    }

    public void OpenItem(string id)
    {
        var item = Find(id);
        if (item is null)
        {
            return;
        }

        try
        {
            string target;
            if (item.IsImage)
            {
                target = GetImagePath(item) ?? throw new FileNotFoundException("The image is missing.");
            }
            else if (item.Kind == ItemKind.Link)
            {
                target = item.Text ?? throw new InvalidOperationException("The link is empty.");
            }
            else
            {
                Directory.CreateDirectory(_paths.DragCacheDirectory);
                target = Path.Combine(_paths.DragCacheDirectory, $"open-{item.Id}.txt");
                File.WriteAllText(target, item.Text ?? "", new UTF8Encoding(false));
            }

            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open an item.", ex);
            UserNotification?.Invoke("无法打开这个项目。");
        }
    }

    public bool DiscardItem(string id)
    {
        var item = Find(id);
        if (item is null)
        {
            return false;
        }

        _items.Remove(item);
        _ocrGeneration.Remove(item.Id);
        DisposeStorage(item);
        SaveItems();
        ItemsChanged?.Invoke();
        AppLog.Info($"Took down {item.Kind}.");
        return true;
    }

    public void Clear()
    {
        if (_items.Count == 0)
        {
            return;
        }

        var removed = _items.ToList();
        _items.Clear();
        _ocrGeneration.Clear();
        foreach (var item in removed)
        {
            DisposeStorage(item);
        }

        SaveItems();
        ItemsChanged?.Invoke();
        AppLog.Info($"Took down everything ({removed.Count}).");
    }

    public int TakeDownNeighbours(string id, bool toTheLeft)
    {
        var index = _items.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return 0;
        }

        var count = toTheLeft ? index : _items.Count - index - 1;
        if (count <= 0)
        {
            return 0;
        }

        var removed = toTheLeft ? _items.GetRange(0, index) : _items.GetRange(index + 1, count);
        foreach (var item in removed)
        {
            _items.Remove(item);
            _ocrGeneration.Remove(item.Id);
            DisposeStorage(item);
        }

        SaveItems();
        ItemsChanged?.Invoke();
        AppLog.Info($"Took down {count} neighbour items.");
        return count;
    }

    public bool UpdateText(string id, string? raw)
    {
        var item = Find(id);
        if (item is null || item.IsImage || !ClipboardClassifier.TryClassify(raw, out var classification))
        {
            return false;
        }

        var hash = ContentHash.ForText(classification.Kind, classification.Text);
        if (_items.Any(other => other.Id != id && other.ContentHash == hash && other.Kind == classification.Kind))
        {
            return false;
        }

        item.Kind = classification.Kind;
        item.Text = classification.Text;
        item.ContentHash = hash;
        SaveItems();
        ItemUpdated?.Invoke(item, false);
        ItemsChanged?.Invoke();
        return true;
    }

    /// <summary>Writes the annotated/cropped PNG over the app-owned image and indexes it again.</summary>
    public bool SaveAnnotatedImage(string id, byte[] png, int pixelWidth, int pixelHeight)
    {
        var item = Find(id);
        var path = item is null ? null : GetImagePath(item);
        if (item is null || path is null || png.Length == 0 || pixelWidth <= 0 || pixelHeight <= 0)
        {
            return false;
        }

        try
        {
            ImageCodec.SaveBytesAtomic(path, png);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not save annotated image.", ex);
            UserNotification?.Invoke("标注结果保存失败，原图没有改变。");
            return false;
        }

        item.ContentHash = ContentHash.ForBytes(item.Kind, png);
        item.PixelWidth = pixelWidth;
        item.PixelHeight = pixelHeight;
        item.OcrState = _ocr?.IsAvailable == true ? OcrState.Pending : OcrState.Unavailable;
        item.OcrText = null;
        item.OcrLanguage = null;
        SaveItems();
        ItemUpdated?.Invoke(item, true);
        ItemsChanged?.Invoke();
        AppLog.Info("Saved an annotated image and queued OCR again.");
        if (item.OcrState == OcrState.Pending)
        {
            ScheduleOcr(item, reset: false);
        }

        return true;
    }

    /// <summary>After a drag, files moved out by Explorer disappear; take those cards down.</summary>
    public void PruneMissing()
    {
        var removed = new List<LineItem>();
        foreach (var item in _items.Where(item => item.IsImage))
        {
            var path = GetImagePath(item);
            if (path is null || !File.Exists(path))
            {
                removed.Add(item);
            }
        }

        if (removed.Count == 0)
        {
            return;
        }

        foreach (var item in removed)
        {
            _items.Remove(item);
            _ocrGeneration.Remove(item.Id);
        }

        SaveItems();
        ItemsChanged?.Invoke();
        AppLog.Info($"Pruned {removed.Count} image(s) that were moved away.");
    }

    // MARK: Helpers

    private string MakeStoredPath(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        var root = _paths.DataDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return normalized.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            ? Path.GetRelativePath(_paths.DataDirectory, normalized)
            : normalized;
    }

    private double NextTilt() => Random.Shared.NextDouble() * 5.0 - 2.5;

    private void DisposeStorage(LineItem item)
    {
        if (!item.IsImage)
        {
            return;
        }

        var path = GetImagePath(item);
        if (path is not null && File.Exists(path))
        {
            _disposer.Recycle(path);
        }
    }

    private void SaveItems()
    {
        try
        {
            _store.Save(_items);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not persist the line.", ex);
            UserNotification?.Invoke("晾衣绳的更改未能写入磁盘。");
        }
    }
}
