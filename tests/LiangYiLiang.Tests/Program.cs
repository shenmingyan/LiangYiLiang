using LiangYiLiang.Core;

namespace LiangYiLiang.Tests;

internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = [];

    private static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Run("链接识别：https / http / www / 非链接", ClassifierLinks);
        Run("文本清理：空值、换行、长度、隐私边界", ClassifierText);
        Run("搜索：OCR、文本、链接、多词与类型词", SearchBasics);
        Run("搜索：空查询排序、片段与空结果", SearchEdgeCases);
        Run("OCR 文本：去掉中文字符间空格、保留英文词与换行", OcrTextNormalization);
        Run("设置：默认值、归一化与读写", SettingsRoundTrip);
        Run("设置：损坏文件隔离与恢复默认", SettingsCorruption);
        Run("设置：自定义快捷键的校验与持久化", HotkeySettingsRoundTrip);
        Run("设置：截图保存文件夹可修改（C 盘也允许）", ScreenshotFolderSettings);
        Run("设置：截图与剪贴板分类开关、旧版迁移", ToggleAndClipboardKindSettings);
        Run("快捷键：解析、格式化与边界", HotkeyGestures);
        Run("晾衣绳存储：完整往返与损坏恢复", LineStoreRoundTrip);
        Run("数据目录：路径解析不会越界", AppPathsStayInside);
        Run("数据目录：默认与程序同目录", AppPathsBesideProgram);
        Run("旧数据迁移：从用户目录移到安装目录", LegacyDataMovesBesideProgram);
        Run("容量规则与原项目 3–12 限制一致", CapacityRulesWork);
        Run("内容哈希：区分类型与内容大小写", ContentHashing);

        Console.WriteLine();
        Console.WriteLine($"通过 {_passed} 项，失败 {Failures.Count} 项。");
        foreach (var failure in Failures)
        {
            Console.WriteLine("  ✗ " + failure);
        }

        return Failures.Count == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        var before = Failures.Count;
        try
        {
            test();
        }
        catch (Exception ex)
        {
            Failures.Add($"{name}: 未处理异常 {ex.GetType().Name}: {ex.Message}");
        }

        if (Failures.Count == before)
        {
            _passed++;
            Console.WriteLine("✓ " + name);
        }
        else
        {
            Console.WriteLine("✗ " + name);
        }
    }

    private static void ClassifierLinks()
    {
        AssertLink("https://example.com/path?q=1#part", ItemKind.Link);
        AssertLink("http://localhost:3000/", ItemKind.Link);
        AssertLink("www.example.com", ItemKind.Link, "https://www.example.com/");
        AssertLink("  https://github.com/shenmingyan/tendedero  ", ItemKind.Link);
        AssertLink("ftp://example.com/file", ItemKind.Text);
        AssertLink("example.com", ItemKind.Text);
        AssertLink("https://example.com 复制这段内容", ItemKind.Text);
        AssertLink("https://example.com/\n第二行", ItemKind.Text);
        AssertLink("mailto:someone@example.com", ItemKind.Text);
        Assert(!ClipboardClassifier.TryClassify(" \r\n\t ", out _), "纯空白不应成为项目");
        Assert(!ClipboardClassifier.TryClassify(null, out _), "null 不应成为项目");
    }

    private static void AssertLink(string input, ItemKind kind, string? expected = null)
    {
        Assert(ClipboardClassifier.TryClassify(input, out var result), $"无法分类：{input}");
        AssertEqual(kind, result.Kind, $"类型错误：{input}");
        if (expected is not null)
        {
            AssertEqual(expected, result.Text, $"归一化错误：{input}");
        }
    }

    private static void ClassifierText()
    {
        Assert(ClipboardClassifier.TryClassify("第一行\r\n第二行\0", out var result), "普通文本分类失败");
        AssertEqual(ItemKind.Text, result.Kind, "普通文本被误判为链接");
        AssertEqual("第一行\n第二行", result.Text, "换行或空字符未清理");

        var longText = new string('晾', ClipboardClassifier.MaxTextLength + 50);
        Assert(ClipboardClassifier.TryClassify(longText, out result), "长文本分类失败");
        AssertEqual(ClipboardClassifier.MaxTextLength, result.Text.Length, "文本未截断到上限");

        var longLinkTail = new string('a', ClipboardClassifier.MaxLinkLength);
        AssertLink("https://example.com/" + longLinkTail, ItemKind.Text);
    }

    private static void SearchBasics()
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(8));
        var text = new LineItem
        {
            Kind = ItemKind.Text, Text = "今天下午三点开会，讨论晾衣绳的搜索交互。",
            CreatedAt = now, OcrState = OcrState.NotApplicable,
        };
        var link = new LineItem
        {
            Kind = ItemKind.Link, Text = "https://github.com/shenmingyan/tendedero",
            CreatedAt = now.AddMinutes(1), OcrState = OcrState.NotApplicable,
        };
        var shot = new LineItem
        {
            Kind = ItemKind.Screenshot, OcrText = "设计稿：晾衣绳 搜索 按钮", OcrState = OcrState.Done,
            CreatedAt = now.AddMinutes(2),
        };
        var english = new LineItem
        {
            Kind = ItemKind.Image, OcrText = "Quarterly Report Q4", OcrState = OcrState.Done,
            CreatedAt = now.AddMinutes(3),
        };
        var pending = new LineItem
        {
            Kind = ItemKind.Screenshot, OcrState = OcrState.Pending, CreatedAt = now.AddMinutes(4),
        };
        var items = new[] { text, link, shot, english, pending };

        var hits = SearchService.Search(items, "晾衣绳");
        Assert(hits.Any(hit => hit.Item == text) && hits.Any(hit => hit.Item == shot), "应同时命中文本与截图 OCR");
        Assert(hits.All(hit => hit.Item != link && hit.Item != english), "不相关项目不应命中");

        hits = SearchService.Search(items, "搜索 按钮");
        AssertEqual(1, hits.Count, "多词搜索应同时满足所有词");
        AssertEqual(shot, hits[0].Item, "多词搜索命中了错误项目");
        Assert(hits[0].Snippet.Contains("搜索", StringComparison.Ordinal), "片段应包含查询词");

        hits = SearchService.Search(items, "GITHUB");
        AssertEqual(1, hits.Count, "链接搜索应忽略大小写");
        AssertEqual(link, hits[0].Item, "链接搜索命中了错误项目");

        hits = SearchService.Search(items, "report q4");
        AssertEqual(english, hits.Single().Item, "英文 OCR 多词搜索失败");

        hits = SearchService.Search(items, "截图");
        Assert(hits.Any(hit => hit.Item == pending), "类型词应能找到 OCR 仍在识别的截图");
        Assert(hits.All(hit => hit.Item.IsImage), "类型词“截图”不应命中文本或链接");

        hits = SearchService.Search(items, "不存在的关键词");
        AssertEqual(0, hits.Count, "无关查询应返回空");
    }

    private static void SearchEdgeCases()
    {
        var older = new LineItem
        {
            Kind = ItemKind.Text, Text = "较早的内容",
            CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };
        var newer = new LineItem
        {
            Kind = ItemKind.Text, Text = "较新的内容",
            CreatedAt = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
        };
        var items = new[] { older, newer };

        var all = SearchService.Search(items, "  ");
        AssertEqual(2, all.Count, "空查询应返回所有项目");
        AssertEqual(newer, all[0].Item, "空查询应按最新优先排序");
        Assert(all.All(hit => hit.Snippet.Length > 0), "结果片段不应为空");
        AssertEqual(0, SearchService.Search(items, "没有相关内容").Count, "空结果数量错误");

        var longItem = new LineItem
        {
            Kind = ItemKind.Screenshot, OcrState = OcrState.Done,
            OcrText = new string('前', 300) + "目标词" + new string('后', 300),
            CreatedAt = newer.CreatedAt,
        };
        var longHits = SearchService.Search([longItem], "目标词");
        AssertEqual(1, longHits.Count, "长文本中的关键词应命中");
        Assert(longHits[0].Snippet.Contains("目标词", StringComparison.Ordinal), "长片段应围绕命中词截取");
        Assert(longHits[0].Snippet.StartsWith('…'), "偏移后的片段应有省略号");
    }

    private static void SettingsRoundTrip()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path);
        var service = new SettingsService(paths);
        var defaults = service.Load();
        Assert(defaults.ClipboardWatchEnabled, "剪贴板监听应默认开启");
        Assert(defaults.OpensFromTopEdge, "顶部悬停应默认开启");
        Assert(defaults.PeeksAtNew, "新内容探出应默认开启");
        AssertEqual("medium", defaults.Size, "默认尺寸应为中");
        AssertEqual(0, defaults.KeepOnLine, "默认保留数量应为放得下");

        service.Update(settings =>
        {
            settings.Size = "giant";
            settings.KeepOnLine = 7;
            settings.ClipboardWatchEnabled = false;
            settings.Welcomed = true;
        });
        var reloaded = new SettingsService(paths).Load();
        AssertEqual("medium", reloaded.Size, "非法尺寸应回到 medium");
        AssertEqual(0, reloaded.KeepOnLine, "非法保留数量应回到放得下");
        Assert(!reloaded.ClipboardWatchEnabled, "设置未持久化");
        Assert(reloaded.Welcomed, "首次运行标记未持久化");

        service.Update(settings => settings.KeepOnLine = 50);
        AssertEqual(50, new SettingsService(paths).Load().KeepOnLine, "合法保留数量未持久化");
    }

    private static void OcrTextNormalization()
    {
        AssertEqual("把灵感先挂起来", OcrTextNormalizer.Normalize("把 灵 感 先 挂 起 来"), "中文单字间空格未去除");
        AssertEqual("把灵感挂起来·中文OCR识别测试2026",
            OcrTextNormalizer.Normalize("把 灵 感 挂 起 来 · 中 文 OCR 识 别 测 试 2026"), "中英混排空格处理错误");
        AssertEqual("Quarterly Report Q4", OcrTextNormalizer.Normalize("  Quarterly   Report   Q4  "), "英文词间空格应保留为一个");
        AssertEqual("第一行\n第二行", OcrTextNormalizer.Normalize("第一行\r\n  第二行"), "换行不应被合并");
        AssertEqual("", OcrTextNormalizer.Normalize(" \n\t "), "空白 OCR 应返回空串");
        AssertEqual("", OcrTextNormalizer.Normalize(null), "null OCR 应返回空串");
    }

    private static void SettingsCorruption()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path);
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.SettingsFile, "{not valid json");
        var loaded = new SettingsService(paths).Load();
        AssertEqual(true, loaded.ClipboardWatchEnabled, "损坏设置应恢复默认值");
        Assert(Directory.GetFiles(paths.DataDirectory, "settings.json.corrupt-*").Length == 1, "损坏设置应被隔离备份");
    }

    private static void HotkeySettingsRoundTrip()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path);
        var service = new SettingsService(paths);
        var defaults = service.Load();
        AssertEqual("Ctrl+Alt+T", defaults.ToggleLineHotkey, "默认显示/隐藏快捷键错误");
        AssertEqual("Ctrl+Alt+S", defaults.ScreenshotHotkey, "默认截图快捷键错误");
        AssertEqual("Ctrl+Alt+F", defaults.SearchHotkey, "默认搜索快捷键错误");

        service.Update(settings =>
        {
            settings.ScreenshotHotkey = "alt+ctrl+printscreen";
            settings.SearchHotkey = "";
            settings.ToggleLineHotkey = "not a valid key";
        });
        var reloaded = new SettingsService(paths).Load();
        AssertEqual("Ctrl+Alt+PrintScreen", reloaded.ScreenshotHotkey, "自定义截图快捷键未持久化或未规范化");
        AssertEqual("", reloaded.SearchHotkey, "空快捷键应表示未设置并保持为空");
        AssertEqual("Ctrl+Alt+T", reloaded.ToggleLineHotkey, "非法快捷键应回到默认值");
    }

    private static void ScreenshotFolderSettings()
    {
        // The product rejects C:, so this test must live on the workspace drive.
        var root = Path.Combine(AppContext.BaseDirectory, ".testdata",
            "screenshot-folder-" + Guid.NewGuid().ToString("N"));
        try
        {
            var installDir = Path.Combine(root, "LiangYiLiang");
            Directory.CreateDirectory(installDir);
            var paths = AppPaths.ForBaseDirectory(installDir);
            var service = new SettingsService(paths);
            AssertEqual("", service.Load().ScreenshotFolder, "默认应使用安装文件夹里的 Images");

            var custom = Path.Combine(root, "My Screenshots");
            service.Update(settings => settings.ScreenshotFolder = custom);
            var reloaded = new SettingsService(paths).Load();
            AssertEqual(Path.GetFullPath(custom), reloaded.ScreenshotFolder, "自定义截图保存文件夹未持久化");

            service.Update(settings => settings.ScreenshotFolder = @"C:\Screenshots");
            AssertEqual(@"C:\Screenshots", new SettingsService(paths).Load().ScreenshotFolder, "C 盘的截图文件夹应被允许");

            service.Update(settings => settings.ScreenshotFolder = installDir);
            AssertEqual("", new SettingsService(paths).Load().ScreenshotFolder, "不能把截图直接保存到安装文件夹本身");

            var inside = Path.Combine(installDir, "Shots");
            service.Update(settings => settings.ScreenshotFolder = inside);
            AssertEqual(Path.GetFullPath(inside), new SettingsService(paths).Load().ScreenshotFolder,
                "安装文件夹里的子文件夹应可作为截图保存位置");

            service.Update(settings => settings.ScreenshotFolder = paths.ImagesDirectory);
            AssertEqual("", new SettingsService(paths).Load().ScreenshotFolder,
                "选择默认 Images 文件夹应保持可随安装目录移动的默认值");

            Assert(ScreenshotFolderRules.TryNormalize(@"C:\Shots", installDir, out var cNormalized, out _)
                   && cNormalized == @"C:\Shots", "C 盘截图文件夹应允许选择");
            Assert(ScreenshotFolderRules.TryNormalize(custom, installDir, out var normalized, out _)
                   && normalized == Path.GetFullPath(custom), "合法截图文件夹应规范化成功");
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }

    private static void HotkeyGestures()
    {
        Assert(HotkeyGesture.TryParse("Ctrl+Alt+S", out var screenshot), "默认截图快捷键应可解析");
        AssertEqual(HotkeyModifiers.Control | HotkeyModifiers.Alt, screenshot.Modifiers, "截图快捷键修饰键错误");
        AssertEqual(0x53, screenshot.VirtualKey, "截图快捷键主键错误");
        AssertEqual("Ctrl+Alt+S", screenshot.ToDisplayString(), "快捷键格式化错误");
        Assert(HotkeyGesture.TryParse("alt+ctrl+s", out var reordered) && reordered == screenshot,
            "修饰键顺序应与解析顺序无关");
        Assert(HotkeyGesture.TryParse("PrintScreen", out var printScreen)
               && printScreen.Modifiers == HotkeyModifiers.None, "Print Screen 应可单独用作截图快捷键");
        Assert(HotkeyGesture.TryParse("F12", out _), "功能键应可单独使用");
        Assert(!HotkeyGesture.TryParse("S", out _), "单个字母不应被接受为全局快捷键");
        Assert(!HotkeyGesture.TryParse("Shift+S", out _), "仅 Shift 不应被接受");
        Assert(!HotkeyGesture.TryParse("Ctrl+Alt+不存在的键", out _), "不支持的按键应被拒绝");
        Assert(!HotkeyGesture.TryParse("Ctrl+Ctrl+S", out _), "重复修饰键应被拒绝");
        Assert(HotkeyGesture.TryCreate(0x7B, HotkeyModifiers.Control | HotkeyModifiers.Windows, out var combined, out _)
               && combined.ToDisplayString() == "Ctrl+Win+F12", "组合键格式化错误");
    }

    private static void ToggleAndClipboardKindSettings()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path);
        File.WriteAllText(paths.SettingsFile, "{\"ClipboardWatchEnabled\":false,\"Size\":\"small\"}");
        var legacy = new SettingsService(paths).Load();
        Assert(!legacy.ClipboardImages && !legacy.ClipboardText && !legacy.ClipboardLinks
               && !legacy.ClipboardWatchEnabled, "旧版关闭总开关后，图片/文字/链接三类都应关闭");

        var service = new SettingsService(paths);
        service.Update(settings => settings.ClipboardText = true);
        var one = new SettingsService(paths).Load();
        Assert(one.ClipboardWatchEnabled && one.ClipboardText
               && !one.ClipboardImages && !one.ClipboardLinks, "只开启文字类时，其他两类应保持关闭");

        service.Update(settings =>
        {
            settings.ClipboardWatchEnabled = false;
            settings.ClipboardImages = true;
            settings.ClipboardText = false;
            settings.ClipboardLinks = false;
            settings.AutoCopyScreenshots = false;
            settings.HoverMagnify = false;
            settings.ScreenshotsEnabled = false;
        });
        var changed = new SettingsService(paths).Load();
        Assert(changed.ClipboardWatchEnabled && changed.ClipboardImages, "总开关应由分类开关自动归一化");
        Assert(!changed.AutoCopyScreenshots && !changed.HoverMagnify && !changed.ScreenshotsEnabled,
            "截图回执、悬停放大、接管截图开关未持久化");
    }

    private static void AppPathsBesideProgram()
    {
        using var temp = new TempDirectory();
        var installDir = Path.Combine(temp.Path, "D Drive", "LiangYiLiang");
        Directory.CreateDirectory(installDir);
        var paths = AppPaths.ForBaseDirectory(installDir);
        AssertEqual(Path.GetFullPath(installDir), paths.DataDirectory, "默认数据目录应等于程序所在目录");
        AssertEqual(Path.Combine(paths.DataDirectory, "settings.json"), paths.SettingsFile, "设置文件应位于安装目录");
        AssertEqual(Path.Combine(paths.DataDirectory, "Images"), paths.ImagesDirectory, "图片应位于安装目录");
    }

    private static void LegacyDataMovesBesideProgram()
    {
        using var temp = new TempDirectory();
        var legacy = Path.Combine(temp.Path, "LocalAppData", "LiangYiLiang");
        var destination = Path.Combine(temp.Path, "D Drive", "LiangYiLiang");
        Directory.CreateDirectory(Path.Combine(legacy, "Images"));
        Directory.CreateDirectory(Path.Combine(legacy, "Logs"));
        File.WriteAllText(Path.Combine(legacy, "settings.json"), "{\"SoundEnabled\":false}");
        File.WriteAllText(Path.Combine(legacy, "Images", "one.png"), "png");
        var moved = LegacyDataMigration.MigrateIfPresent(legacy, destination);
        AssertEqual(0, moved.Warnings.Count, "正常迁移不应有警告：" + string.Join("；", moved.Warnings));
        Assert(File.Exists(Path.Combine(destination, "settings.json")), "旧设置未迁移到安装目录");
        Assert(File.Exists(Path.Combine(destination, "Images", "one.png")), "旧图片未迁移到安装目录");
        Assert(!File.Exists(Path.Combine(legacy, "settings.json")), "迁移后旧位置不应残留设置");
        Assert(!Directory.Exists(legacy), "旧数据已全部迁移且为空时，应移除旧目录");

        var legacy2 = Path.Combine(temp.Path, "LocalAppData2", "LiangYiLiang");
        var destination2 = Path.Combine(temp.Path, "D Drive", "LiangYiLiang-2");
        Directory.CreateDirectory(legacy2);
        Directory.CreateDirectory(destination2);
        File.WriteAllText(Path.Combine(legacy2, "settings.json"), "{\"Source\":\"old\"}");
        File.WriteAllText(Path.Combine(destination2, "settings.json"), "{\"Source\":\"new\"}");
        LegacyDataMigration.MigrateIfPresent(legacy2, destination2);
        AssertEqual("{\"Source\":\"new\"}", File.ReadAllText(Path.Combine(destination2, "settings.json")),
            "迁移不应覆盖安装目录已有数据");
        Assert(File.Exists(Path.Combine(legacy2, "settings.json")), "未迁移的旧文件应留在原处");
    }

    private static void LineStoreRoundTrip()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path);
        var store = new LineStore(paths);
        AssertEqual(0, store.Load().Count, "没有数据文件时应返回空列表");

        var createdAt = new DateTimeOffset(2026, 12, 20, 9, 30, 0, TimeSpan.FromHours(8));
        var items = new List<LineItem>
        {
            new()
            {
                Id = "shot-1", Kind = ItemKind.Screenshot, RelativePath = "Images/shot.png",
                OcrText = "识别出的文字", OcrState = OcrState.Done, OcrLanguage = "zh-Hans-CN",
                ContentHash = "abc", CreatedAt = createdAt, TiltDegrees = 1.25,
                PixelWidth = 800, PixelHeight = 600,
            },
            new()
            {
                Id = "link-1", Kind = ItemKind.Link, Text = "https://example.com/",
                ContentHash = "def", CreatedAt = createdAt.AddSeconds(3), TiltDegrees = -2.0,
            },
        };
        store.Save(items);
        var loaded = store.Load();
        AssertEqual(2, loaded.Count, "往返后数量不一致");
        AssertEqual(ItemKind.Screenshot, loaded[0].Kind, "截图类型未保留");
        AssertEqual(OcrState.Done, loaded[0].OcrState, "OCR 状态未保留");
        AssertEqual("识别出的文字", loaded[0].OcrText, "OCR 文本未保留");
        AssertEqual(1.25, loaded[0].TiltDegrees, "倾角未保留");
        AssertEqual("https://example.com/", loaded[1].Text, "链接未保留");
        AssertEqual(OcrState.NotApplicable, loaded[1].OcrState, "非图片不应有 OCR 状态");
        File.WriteAllText(paths.LineFile, "[broken");
        AssertEqual(0, store.Load().Count, "损坏的晾衣绳文件应恢复为空");
        Assert(Directory.GetFiles(paths.DataDirectory, "line.json.corrupt-*").Length == 1, "损坏的晾衣绳文件应被隔离");
    }

    private static void AppPathsStayInside()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path);
        paths.EnsureCreated();
        var nested = Path.Combine(paths.ImagesDirectory, "a.png");
        AssertEqual(nested, paths.Resolve("Images/a.png"), "合法相对路径解析错误");
        AssertEqual(Path.Combine("Images", "a.png"), paths.MakeRelative(nested), "相对路径生成错误");
        AssertThrows<InvalidOperationException>(() => paths.Resolve("..\\outside.png"), "应拒绝越界相对路径");
        AssertThrows<InvalidOperationException>(() => paths.MakeRelative(Path.Combine(temp.Path, "..", "outside.png")), "应拒绝目录外文件");
        Assert(File.Exists(paths.LineFile) == false, "空白数据目录不应意外创建 JSON 文件");
    }

    private static void CapacityRulesWork()
    {
        AssertEqual(7, CapacityRules.VisibleCount(1536, 174), "1536 宽应容纳 7 张");
        AssertEqual(3, CapacityRules.VisibleCount(300, 174), "窄屏下限应为 3");
        AssertEqual(12, CapacityRules.VisibleCount(4000, 174), "超宽屏上限应为 12");
        AssertEqual(8, CapacityRules.VisibleCount(0, 174), "缺失宽度应回退到 8");
        AssertEqual(8, CapacityRules.ItemLimit(8, 0), "放得下模式上限应等于可见数量");
        AssertEqual(25, CapacityRules.ItemLimit(8, 25), "保留 25 项不应被可见数量压低");
        AssertEqual(25, CapacityRules.ItemLimit(12, 25), "保留 25 项时上限应为 25");
    }

    private static void ContentHashing()
    {
        var text = ContentHash.ForText(ItemKind.Text, "Hello");
        AssertEqual(text, ContentHash.ForText(ItemKind.Text, "Hello"), "相同内容哈希应一致");
        Assert(text != ContentHash.ForText(ItemKind.Link, "Hello"), "不同项目类型应区分哈希");
        Assert(text != ContentHash.ForText(ItemKind.Text, "hello"), "哈希应区分大小写内容");
        AssertEqual(64, text.Length, "SHA-256 十六进制长度应为 64");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            Failures.Add(message);
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            Failures.Add($"{message}（期望 {expected}，实际 {actual}）");
        }
    }

    private static void AssertThrows<T>(Action action, string message)
        where T : Exception
    {
        try
        {
            action();
            Failures.Add(message + "（没有抛出异常）");
        }
        catch (T)
        {
            // Expected.
        }
        catch (Exception ex)
        {
            Failures.Add($"{message}（异常类型为 {ex.GetType().Name}）");
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "liangyiliang-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup for test temp folders.
            }
        }
    }
}
