using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiangYiLiang.App.Interop;
using LiangYiLiang.App.Services;
using LiangYiLiang.App.Views;
using LiangYiLiang.Core;
using LiangYiLiang.Setup;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingImaging = System.Drawing.Imaging;
using DrawingText = System.Drawing.Text;
using Forms = System.Windows.Forms;

namespace LiangYiLiang.App.Diagnostics;

/// <summary>
/// `LiangYiLiang.exe --self-test report.md` exercises the real services and
/// windows without taking input focus: XAML construction, OCR, offline search,
/// off-screen rendering, the annotation pipeline and the capture overlay logic.
/// It is also used to regenerate the verification artifacts in docs/.
/// </summary>
internal static class SelfTestRunner
{
    private sealed record TestResult(string Name, bool Passed, string Detail);

    private sealed class TempDisposer : IFileDisposer
    {
        public void Recycle(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
                // Best effort for a throw-away test directory.
            }
        }
    }

    private static readonly List<Window> WindowsToClose = [];

    public static async Task<int> RunAsync(string reportPath)
    {
        var results = new List<TestResult>();
        var reportFull = Path.GetFullPath(reportPath);
        var reportDirectory = Path.GetDirectoryName(reportFull) ?? Environment.CurrentDirectory;
        Directory.CreateDirectory(reportDirectory);
        var artifacts = Path.Combine(reportDirectory, Path.GetFileNameWithoutExtension(reportFull) + "-artifacts");
        Directory.CreateDirectory(artifacts);
        var tempData = Path.Combine(Path.GetTempPath(), "liangyiliang-selftest-" + Guid.NewGuid().ToString("N"));

        void Check(string name, Action test)
        {
            try
            {
                test();
                results.Add(new TestResult(name, true, "通过"));
                Console.WriteLine("PASS " + name);
            }
            catch (Exception ex)
            {
                var detail = ex.GetType().Name + ": " + ex.Message;
                results.Add(new TestResult(name, false, detail));
                Console.WriteLine("FAIL " + name + " — " + detail);
            }
        }

        try
        {
            Directory.CreateDirectory(tempData);
            var paths = new AppPaths(tempData);
            paths.EnsureCreated();
            var settings = new SettingsService(paths);
            settings.Load();
            settings.Update(s =>
            {
                s.Welcomed = true;
                s.ClipboardWatchEnabled = false;
            });
            var ocr = new OcrService();
            var controller = new LineController(paths, new LineStore(paths), settings, new TempDisposer(), ocr);
            controller.Load();

            BitmapSource firstImage;
            BitmapSource posterImage;
            using (var sample = CreateOcrSampleBitmap())
            {
                sample.Save(Path.Combine(artifacts, "ocr-sample.png"), DrawingImaging.ImageFormat.Png);
                firstImage = ImageCodec.FromDrawingBitmap(sample);
            }

            using (var poster = CreatePosterBitmap())
            {
                poster.Save(Path.Combine(artifacts, "poster-sample.png"), DrawingImaging.ImageFormat.Png);
                posterImage = ImageCodec.FromDrawingBitmap(poster);
            }

            Check("Windows OCR 有可用识别语言", () =>
            {
                if (!ocr.IsAvailable)
                {
                    throw new InvalidOperationException("Windows OCR 没有可用语言");
                }

                Console.WriteLine("OCR engine: " + ocr.LanguageSummary);
            });

            var textItem = controller.AddTextOrLink("会议纪要：把晾衣绳放在屏幕顶部，需要时再滑出来。");
            var linkItem = controller.AddTextOrLink("https://github.com/shenmingyan/tendedero");
            var shotItem = controller.AddImage(firstImage, ItemKind.Screenshot, dedupe: false);
            var posterItem = controller.AddImage(posterImage, ItemKind.Screenshot, dedupe: false);

            Check("复制文本、链接与图片分别挂上晾衣绳", () =>
            {
                if (textItem is null || linkItem is null || shotItem is null || posterItem is null || controller.Items.Count != 4)
                {
                    throw new InvalidOperationException("项目数量或类型不正确");
                }

                if (textItem.Kind != ItemKind.Text || linkItem.Kind != ItemKind.Link || shotItem.Kind != ItemKind.Screenshot)
                {
                    throw new InvalidOperationException("项目类型不正确");
                }
            });

            Check("重复文本不会重复挂上", () =>
            {
                if (controller.AddTextOrLink("会议纪要：把晾衣绳放在屏幕顶部，需要时再滑出来。") is not null)
                {
                    throw new InvalidOperationException("重复文本被再次添加");
                }
            });

            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < TimeSpan.FromSeconds(20)
                   && (shotItem?.OcrState == OcrState.Pending || posterItem?.OcrState == OcrState.Pending))
            {
                await Task.Delay(150);
            }

            Check("截图挂上后在本机完成 OCR 并规范化文本", () =>
            {
                if (shotItem is null)
                {
                    throw new InvalidOperationException("截图没有挂上");
                }

                if (shotItem.OcrState != OcrState.Done)
                {
                    throw new InvalidOperationException("OCR 状态为 " + shotItem.OcrState);
                }

                Console.WriteLine("OCR text: " + shotItem.OcrText);
                if (shotItem.OcrText is null || !shotItem.OcrText.Contains("把灵感先挂起来", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("OCR 没有识别出预期文字：" + shotItem.OcrText);
                }
            });

            Check("离线搜索能命中 OCR 文字、文本和链接", () =>
            {
                var ocrHits = SearchService.Search(controller.Items, "灵感");
                var textHits = SearchService.Search(controller.Items, "会议");
                var linkHits = SearchService.Search(controller.Items, "GITHUB");
                if (!ocrHits.Any(hit => ReferenceEquals(hit.Item, shotItem))
                    || !textHits.Any(hit => ReferenceEquals(hit.Item, textItem))
                    || !linkHits.Any(hit => ReferenceEquals(hit.Item, linkItem)))
                {
                    throw new InvalidOperationException("至少一种内容没有被搜索命中");
                }
            });

            Check("屏幕像素捕获 API 可用（只在内存中验证，不落盘）", () =>
            {
                var bounds = Forms.SystemInformation.VirtualScreen;
                if (bounds.Width < 64 || bounds.Height < 64)
                {
                    throw new InvalidOperationException("没有可用的显示区域");
                }

                using var sample = new Drawing.Bitmap(48, 36, DrawingImaging.PixelFormat.Format32bppArgb);
                using (var graphics = Drawing.Graphics.FromImage(sample))
                {
                    graphics.CopyFromScreen(bounds.Right - 48, bounds.Top + 16, 0, 0, sample.Size,
                        Drawing.CopyPixelOperation.SourceCopy);
                }

                using var cropped = sample.Clone(new Drawing.Rectangle(0, 0, 24, 18), sample.PixelFormat);
                _ = cropped.GetPixel(0, 0);
                Console.WriteLine($"Screen capture OK ({bounds.Width}×{bounds.Height} virtual pixels).");
            });

            // The real line window, shown off-screen so the test never flashes on the desktop.
            LineWindow? lineWindow = null;
            try
            {
                lineWindow = new LineWindow(controller) { ShowActivated = false, Topmost = false };
                WindowsToClose.Add(lineWindow);
                var handle = new WindowInteropHelper(lineWindow).EnsureHandle();
                await Task.Delay(300);
                lineWindow.PrepareOffscreenRender();
                await Task.Delay(80);
                lineWindow.Show();
                await Task.Delay(450);
                lineWindow.UpdateLayout();
                var snapshot = RenderElement(lineWindow.Root);
                SavePng(snapshot, Path.Combine(artifacts, "line-transparent.png"));
                var preview = CompositePreview(snapshot, snapshot.PixelWidth, Math.Max(1, snapshot.PixelHeight));
                SavePng(preview, Path.Combine(artifacts, "line-preview.png"));
                var closeupWidth = Math.Min(snapshot.PixelWidth, 1180);
                var closeupX = Math.Max(0, (snapshot.PixelWidth - closeupWidth) / 2);
                var closeup = new CroppedBitmap(preview,
                    new Int32Rect(closeupX, 0, closeupWidth, Math.Min(preview.PixelHeight, 252)));
                SavePng(closeup, Path.Combine(artifacts, "line-closeup.png"));
                Check("主晾衣绳窗口完成布局并渲染出快照", () =>
                {
                    if (snapshot.PixelWidth < 600 || snapshot.PixelHeight < 120)
                    {
                        throw new InvalidOperationException($"快照尺寸异常：{snapshot.PixelWidth}×{snapshot.PixelHeight}");
                    }

                    if (lineWindow.CardCount == 0)
                    {
                        throw new InvalidOperationException("窗口没有为已恢复的项目创建卡片");
                    }
                });

                Check("卡片屏幕命中坐标与窗口物理像素一致（支持高 DPI）", () =>
                {
                    var card = lineWindow.Cards.FirstOrDefault();
                    if (card is null)
                    {
                        throw new InvalidOperationException("没有卡片可用于坐标检查");
                    }

                    var dpi = VisualTreeHelper.GetDpi(lineWindow);
                    NativeMethods.GetWindowRect(handle, out var windowRect);
                    var actual = card.PointToScreen(new Point(0, 0));
                    var relative = card.TransformToAncestor(lineWindow.Root).Transform(new Point(0, 0));
                    var expectedX = windowRect.Left + relative.X * dpi.DpiScaleX;
                    var expectedY = windowRect.Top + relative.Y * dpi.DpiScaleY;
                    Console.WriteLine($"DPI {dpi.DpiScaleX:0.###}; PointToScreen=({actual.X:0.0},{actual.Y:0.0}); expected=({expectedX:0.0},{expectedY:0.0})");
                    if (Math.Abs(actual.X - expectedX) > 2.5 || Math.Abs(actual.Y - expectedY) > 2.5)
                    {
                        throw new InvalidOperationException("PointToScreen 的单位与物理像素不一致，点击穿透在缩放显示器上可能失效");
                    }
                });
            }
            catch (Exception ex)
            {
                Check("主晾衣绳窗口完成布局并渲染出快照", () => throw ex);
            }
            finally
            {
                if (lineWindow is not null)
                {
                    try
                    {
                        lineWindow.Close();
                    }
                    catch (Exception)
                    {
                        // It was never shown if construction failed.
                    }

                    WindowsToClose.Remove(lineWindow);
                }
            }

            // Search palette: the same window class used interactively, measured and rendered off-screen.
            var palette = new SearchPalette(controller);
            WindowsToClose.Add(palette);
            Check("搜索面板 XAML 与关键词高亮可渲染", () =>
            {
                var preview = palette.RenderPreview("灵感", 640);
                SavePng(preview, Path.Combine(artifacts, "search-preview.png"));
                var emptyPreview = palette.RenderPreview("完全不存在的词", 640);
                SavePng(emptyPreview, Path.Combine(artifacts, "search-empty-preview.png"));
                if (preview.PixelWidth < 300 || preview.PixelHeight < 180)
                {
                    throw new InvalidOperationException("搜索面板尺寸异常");
                }
            });

            // Annotation pipeline: shapes, text, crop, undo, full-resolution render and write-back.
            AnnotationSurface? surface = null;
            byte[]? annotatedPng = null;
            Check("标注画面：矩形、箭头、画笔、文字可合成全分辨率 PNG", () =>
            {
                var fullPath = controller.GetImagePath(shotItem!) ?? throw new InvalidOperationException("截图路径不存在");
                surface = new AnnotationSurface(ImageCodec.LoadFull(fullPath));
                var ops = GetOps(surface);
                ops.Add(new ShapeOp
                {
                    Color = Color.FromRgb(255, 84, 72), Thickness = 7, Shape = AnnotationShape.Rectangle,
                    Start = new Point(690, 130), End = new Point(1120, 470),
                });
                ops.Add(new ShapeOp
                {
                    Color = Color.FromRgb(255, 152, 67), Thickness = 8, Shape = AnnotationShape.Arrow,
                    Start = new Point(920, 545), End = new Point(755, 415),
                });
                ops.Add(new StrokeOp
                {
                    Color = Color.FromRgb(59, 130, 246), Thickness = 9,
                    Points = [new Point(96, 420), new Point(128, 448), new Point(160, 426), new Point(192, 458)],
                });
                surface.AddText(new Point(92, 478), "先挂起来，再慢慢整理");
                annotatedPng = surface.RenderFinalPng();
                File.WriteAllBytes(Path.Combine(artifacts, "annotated-original.png"), annotatedPng);
                var decoded = ImageCodec.Decode(annotatedPng);
                if (decoded.PixelWidth != 1200 || decoded.PixelHeight != 620)
                {
                    throw new InvalidOperationException($"标注后尺寸改变：{decoded.PixelWidth}×{decoded.PixelHeight}");
                }

                if (surface.OperationCount < 4 || !surface.CanUndo)
                {
                    throw new InvalidOperationException("标注操作或撤销状态不正确");
                }
            });

            Check("标注结果保存到应用图片并触发重新 OCR", () =>
            {
                if (surface is null || annotatedPng is null || shotItem is null)
                {
                    throw new InvalidOperationException("前置标注没有完成");
                }

                if (!controller.SaveAnnotatedImage(shotItem.Id, annotatedPng, surface.ImageWidth, surface.ImageHeight))
                {
                    throw new InvalidOperationException("SaveAnnotatedImage 返回 false");
                }
            });

            Check("裁剪保留标注结果，撤销可恢复原尺寸", () =>
            {
                if (surface is null)
                {
                    throw new InvalidOperationException("前置标注没有完成");
                }

                var beforeWidth = surface.ImageWidth;
                var beforeHeight = surface.ImageHeight;
                var commit = typeof(AnnotationSurface).GetMethod("CommitCrop", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("找不到 CommitCrop");
                commit.Invoke(surface, [new Rect(80, 40, 900, 480)]);
                var croppedPng = surface.RenderFinalPng();
                File.WriteAllBytes(Path.Combine(artifacts, "annotated-cropped.png"), croppedPng);
                var cropped = ImageCodec.Decode(croppedPng);
                if (cropped.PixelWidth != 900 || cropped.PixelHeight != 480)
                {
                    throw new InvalidOperationException($"裁剪尺寸异常：{cropped.PixelWidth}×{cropped.PixelHeight}");
                }

                if (!surface.Undo() || surface.ImageWidth != beforeWidth || surface.ImageHeight != beforeHeight)
                {
                    throw new InvalidOperationException("撤销没有恢复裁剪前的尺寸");
                }
            });

            var ocrAfterEdit = Stopwatch.StartNew();
            while (ocrAfterEdit.Elapsed < TimeSpan.FromSeconds(20) && shotItem?.OcrState == OcrState.Pending)
            {
                await Task.Delay(150);
            }

            Check("标注保存后 OCR 索引更新为 Done", () =>
            {
                if (shotItem is null || shotItem.OcrState != OcrState.Done || string.IsNullOrWhiteSpace(shotItem.OcrText))
                {
                    throw new InvalidOperationException("重新 OCR 未完成：" + shotItem?.OcrState);
                }
            });

            Check("把标注保存为新图片：追加新卡片，原图字节不变", () =>
            {
                if (shotItem is null || annotatedPng is null)
                {
                    throw new InvalidOperationException("前置标注没有完成");
                }

                var originalPath = controller.GetImagePath(shotItem)
                    ?? throw new InvalidOperationException("找不到原图路径");
                var originalBefore = File.ReadAllBytes(originalPath);
                var countBefore = controller.Items.Count;
                var created = controller.AddImage(ImageCodec.Decode(annotatedPng), shotItem.Kind, dedupe: false);
                if (created is null || created.Id == shotItem.Id || controller.Items.Count != countBefore + 1)
                {
                    throw new InvalidOperationException("保存为新图片没有追加独立卡片");
                }

                var createdPath = controller.GetImagePath(created);
                if (createdPath is null || string.Equals(createdPath, originalPath, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("新图片使用了原图路径");
                }

                if (!originalBefore.SequenceEqual(File.ReadAllBytes(originalPath)))
                {
                    throw new InvalidOperationException("保存为新图片后原图字节发生了变化");
                }
            });

            Check("图片查看器：多帧动图、缩放、旋转与比例裁剪约束正常", () =>
            {
                var gifPath = Path.Combine(artifacts, "viewer-animated.gif");
                var encoder = new GifBitmapEncoder();
                for (var i = 0; i < 3; i++)
                {
                    var visual = new DrawingVisual();
                    using (var dc = visual.RenderOpen())
                    {
                        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb((byte)(60 + i * 60), 120, 200)), null,
                            new Rect(0, 0, 64, 48));
                    }

                    var frame = new RenderTargetBitmap(64, 48, 96, 96, PixelFormats.Pbgra32);
                    frame.Render(visual);
                    frame.Freeze();
                    encoder.Frames.Add(BitmapFrame.Create(frame));
                }

                using (var stream = File.Create(gifPath))
                {
                    encoder.Save(stream);
                }

                var loaded = ImageViewerLoader.Load(gifPath);
                if (!loaded.IsAnimated || loaded.Frames.Count < 2 || loaded.Delays.Count != loaded.Frames.Count)
                {
                    throw new InvalidOperationException("动图没有解码出多帧或缺少帧延时");
                }

                var viewerSurface = new AnnotationSurface(loaded.Frames, loaded.Delays);
                viewerSurface.SetZoom(1.5);
                if (Math.Abs(viewerSurface.Zoom - 1.5) > 0.001)
                {
                    throw new InvalidOperationException("缩放值没有应用");
                }

                viewerSurface.SetCropAspectRatio(4.0 / 3.0);
                var startField = typeof(AnnotationSurface).GetField("_start", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("找不到 _start");
                startField.SetValue(viewerSurface, new Point(10, 10));
                var getCropRect = typeof(AnnotationSurface).GetMethod("GetCropRect", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("找不到 GetCropRect");
                var crop = (Rect)getCropRect.Invoke(viewerSurface, [new Point(100, 30)])!;
                if (crop.Width < 4 || crop.Height < 4 || Math.Abs(crop.Width / crop.Height - 4.0 / 3.0) > 0.01)
                {
                    throw new InvalidOperationException($"4:3 裁剪约束不正确：{crop.Width}×{crop.Height}");
                }

                var beforeWidth = viewerSurface.ImageWidth;
                var beforeHeight = viewerSurface.ImageHeight;
                viewerSurface.Rotate90(clockwise: true);
                if (viewerSurface.ImageWidth != beforeHeight || viewerSurface.ImageHeight != beforeWidth)
                {
                    throw new InvalidOperationException("旋转后图片尺寸不正确");
                }

                if (!viewerSurface.Undo() || viewerSurface.ImageWidth != beforeWidth || viewerSurface.ImageHeight != beforeHeight)
                {
                    throw new InvalidOperationException("旋转撤销没有恢复尺寸");
                }

                if (!ImageViewerRegistration.IsImagePath("example.webp")
                    || !ImageViewerRegistration.OpenCommand.Contains("--view \"%1\"", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("图片查看器注册信息不正确");
                }

                if (!FullscreenDetector.CoversMonitor(new Drawing.Rectangle(0, 0, 1920, 1080), new Drawing.Rectangle(0, 0, 1920, 1080))
                    || FullscreenDetector.CoversMonitor(new Drawing.Rectangle(0, 0, 1920, 1000), new Drawing.Rectangle(0, 0, 1920, 1080))
                    || FullscreenDetector.CoversMonitor(new Drawing.Rectangle(0, 0, 960, 1080), new Drawing.Rectangle(0, 0, 1920, 1080)))
                {
                    throw new InvalidOperationException("全屏窗口判定不正确");
                }
            });

            Check("设置、关于、文本编辑、文字输入与标注窗口的 XAML 均可加载", () =>
            {
                var created = new List<Window>();
                var factories = new (string Name, Func<Window> Make)[]
                {
                    ("设置窗口", () => new SettingsWindow(settings, controller, new StartupService(), null, () => { })),
                    ("关于窗口", () => new AboutWindow()),
                    ("文本编辑窗口", () => new TextEditWindow(controller, textItem!)),
                    ("文字输入对话框", () => new TextInputDialog()),
                    ("标注窗口", () => new AnnotationWindow(controller, shotItem!)),
                    ("图片查看器", () => new ImageViewerWindow()),
                    ("快捷键录制窗口", () => new HotkeyRecorderWindow("区域截图", "Ctrl+Alt+S")),
                    ("卸载窗口", () => new UninstallWindow(Path.Combine(Path.GetTempPath(), "LiangYiLiang-Uninstall-Preview"),
                        new InstallManifest { InstallDirectory = Path.Combine(Path.GetTempPath(), "LiangYiLiang-Uninstall-Preview") },
                        Path.Combine(Path.GetTempPath(), "LiangYiLiang-Data"), new UninstallerService(SetupEnvironment.Resolve()))),
                };
                foreach (var (name, make) in factories)
                {
                    try
                    {
                        var window = make();
                        created.Add(window);
                        WindowsToClose.Add(window);
                    }
                    catch (Exception ex)
                    {
                        var inner = ex;
                        var messages = new List<string>();
                        while (inner is not null)
                        {
                            messages.Add(inner.GetType().Name + ": " + inner.Message);
                            inner = inner.InnerException;
                        }

                        throw new InvalidOperationException(name + " 加载失败 → " + string.Join(" → ", messages), ex);
                    }
                }

                foreach (var window in created)
                {
                    window.Close();
                    WindowsToClose.Remove(window);
                }
            });

            Check("截图选区浮层：完成回调携带正确区域", () =>
            {
                using var source = CreatePosterBitmap();
                using var overlay = new CaptureOverlayForm(source, new Drawing.Rectangle(0, 0, source.Width, source.Height));
                Drawing.Rectangle? selected = null;
                overlay.RegionSelected += rect => selected = rect;
                var finish = typeof(CaptureOverlayForm).GetMethod("Finish", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("找不到 Finish");
                finish.Invoke(overlay, [new Drawing.Rectangle(12, 18, 160, 120)]);
                if (selected != new Drawing.Rectangle(12, 18, 160, 120))
                {
                    throw new InvalidOperationException("选区回调不正确");
                }
            });

            Check("开机自启命令格式与读取接口正常（测试沙箱不写入真实启动项）", () =>
            {
                var command = StartupService.BuildCommand();
                if (!command.Contains("--autostart", StringComparison.OrdinalIgnoreCase) || !command.Contains('"'))
                {
                    throw new InvalidOperationException("启动命令不符合预期：" + command);
                }

                Console.WriteLine("Startup command: " + command);
                // Reading is safe; the sandboxed verification process is not allowed
                // to write HKCU, so the actual toggle is left to a normal user session.
                _ = new StartupService().IsEnabled();
            });
        }
        catch (Exception ex)
        {
            results.Add(new TestResult("自检基础设施", false, ex.GetType().Name + ": " + ex.Message));
            Console.WriteLine("INFRA FAILURE " + ex);
        }
        finally
        {
            foreach (var window in WindowsToClose.ToList())
            {
                try
                {
                    if (window is SearchPalette palette)
                    {
                        palette.ClosePermanently();
                    }
                    else
                    {
                        window.Close();
                    }
                }
                catch (Exception)
                {
                    // Best effort for off-screen test windows.
                }
            }

            WindowsToClose.Clear();
        }

        var passed = results.Count(result => result.Passed);
        var failed = results.Count - passed;
        var report = new StringBuilder();
        report.AppendLine("# LiangYiLiang UI 与集成自检报告");
        report.AppendLine();
        report.AppendLine($"- 运行时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        report.AppendLine($"- 结果：**{passed} 项通过，{failed} 项失败**");
        report.AppendLine("- 命令：`LiangYiLiang.exe --self-test <report.md>`");
        report.AppendLine("- 本自检不读取或修改真实用户数据，使用临时目录；自检使用的窗口在屏幕外渲染，不抢占焦点。");
        report.AppendLine();
        report.AppendLine("## 检查项");
        report.AppendLine();
        foreach (var result in results)
        {
            report.AppendLine($"- [{(result.Passed ? "x" : " ")}] {result.Name}" + (result.Passed ? "" : " — " + result.Detail));
        }

        report.AppendLine();
        report.AppendLine("## 渲染产物");
        report.AppendLine();
        report.AppendLine("- [主晾衣绳透明快照](" + Path.GetFileNameWithoutExtension(reportFull) + "-artifacts/line-transparent.png)");
        report.AppendLine("- [主晾衣绳预览（合成背景）](" + Path.GetFileNameWithoutExtension(reportFull) + "-artifacts/line-preview.png)");
        report.AppendLine("- [主晾衣绳近景](" + Path.GetFileNameWithoutExtension(reportFull) + "-artifacts/line-closeup.png)");
        report.AppendLine("- [搜索面板预览](" + Path.GetFileNameWithoutExtension(reportFull) + "-artifacts/search-preview.png)");
        report.AppendLine("- [搜索空结果预览](" + Path.GetFileNameWithoutExtension(reportFull) + "-artifacts/search-empty-preview.png)");
        report.AppendLine("- [标注结果](" + Path.GetFileNameWithoutExtension(reportFull) + "-artifacts/annotated-original.png)");
        report.AppendLine("- [裁剪与标注结果](" + Path.GetFileNameWithoutExtension(reportFull) + "-artifacts/annotated-cropped.png)");
        report.AppendLine();
        report.AppendLine("## 环境限制与未覆盖的交互");
        report.AppendLine();
        report.AppendLine("- 本次验证环境的桌面自动化授权请求超时，未取得界面控制授权，因此没有用真实鼠标键盘操作悬浮滑出、单击/长按/拖拽、搜索输入和标注工具栏；这些窗口、手势处理代码与布局由编译、离屏渲染和逻辑自检覆盖，仍建议在交互式桌面上做一次人工验收。");
        report.AppendLine("- 验证进程运行在受限沙箱中，HKCU Run 启动项的写入会被环境拒绝；已检查启动命令格式和读取接口，真实“开机自启”勾选需在普通用户会话中验收。");
        report.AppendLine("- OCR 依赖 Windows 已安装的识别语言。本机识别到简体中文（zh-Hans-CN）；没有安装对应 OCR 语言时，截图仍会挂上，但不会产生可搜索的 OCR 文字。");
        File.WriteAllText(reportFull, report.ToString(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(reportDirectory, Path.GetFileNameWithoutExtension(reportFull) + ".json"),
            JsonSerializer.Serialize(new
            {
                timestamp = DateTimeOffset.Now,
                passed,
                failed,
                results,
                artifacts = Directory.GetFiles(artifacts).Select(Path.GetFileName).OrderBy(name => name).ToArray(),
            }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
            new UTF8Encoding(false));

        Console.WriteLine($"Self-test finished: {passed} passed, {failed} failed.");
        try
        {
            if (Directory.Exists(tempData))
            {
                Directory.Delete(tempData, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp directory does not invalidate the test.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }

        Application.Current.Shutdown(failed == 0 ? 0 : 1);
        return failed == 0 ? 0 : 1;
    }

    private static IList GetOps(AnnotationSurface surface)
    {
        var field = typeof(AnnotationSurface).GetField("_ops", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("找不到标注操作列表");
        return (IList)(field.GetValue(surface) ?? throw new InvalidOperationException("标注操作列表为空"));
    }

    private static BitmapSource RenderElement(FrameworkElement element)
    {
        element.UpdateLayout();
        var width = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource CompositePreview(BitmapSource overlay, int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var background = new LinearGradientBrush(
                Color.FromRgb(30, 82, 83), Color.FromRgb(205, 224, 217),
                new Point(0, 0), new Point(1, 1));
            dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
            var glow = new RadialGradientBrush(Color.FromArgb(110, 255, 214, 160), Color.FromArgb(0, 255, 214, 160))
            {
                Center = new Point(0.22, 0.12), GradientOrigin = new Point(0.22, 0.12), RadiusX = 0.75, RadiusY = 1.8,
            };
            dc.DrawRectangle(glow, null, new Rect(0, 0, width, height));
            dc.DrawImage(overlay, new Rect(0, 0, width, height));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void SavePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static Drawing.Bitmap CreateOcrSampleBitmap()
    {
        var bitmap = new Drawing.Bitmap(1200, 620, DrawingImaging.PixelFormat.Format32bppArgb);
        using var g = Drawing.Graphics.FromImage(bitmap);
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = DrawingText.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Drawing.Color.FromArgb(242, 246, 240));
        using (var background = new Drawing2D.LinearGradientBrush(
                   new Drawing.Rectangle(0, 0, 1200, 620),
                   Drawing.Color.FromArgb(244, 247, 240), Drawing.Color.FromArgb(224, 239, 232), 35f))
        {
            g.FillRectangle(background, 0, 0, 1200, 620);
        }

        using (var card = new Drawing.SolidBrush(Drawing.Color.White))
        using (var outline = new Drawing.Pen(Drawing.Color.FromArgb(28, 107, 102), 4f))
        {
            g.FillRoundedRectangle(card, new Drawing.Rectangle(30, 28, 1140, 564), 28);
            g.DrawRoundedRectangle(outline, new Drawing.Rectangle(30, 28, 1140, 564), 28);
        }

        using var titleFont = new Drawing.Font("Microsoft YaHei UI", 72f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var bodyFont = new Drawing.Font("Microsoft YaHei UI", 34f, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Pixel);
        using var titleBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(22, 63, 60));
        using var bodyBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(64, 88, 84));
        using var accent = new Drawing.SolidBrush(Drawing.Color.FromArgb(224, 133, 91));
        g.DrawString("把灵感先挂起来", titleFont, titleBrush, 74, 74);
        g.DrawString("LiangYiLiang · 中文 OCR 识别测试 2026", bodyFont, bodyBrush, 80, 185);
        g.FillRoundedRectangle(accent, new Drawing.Rectangle(80, 270, 128, 10), 5);
        g.DrawString("截图先挂在屏幕顶部，需要时再拿下来。", bodyFont, bodyBrush, 80, 310);
        g.DrawString("Click to copy · 长按标注 · 拖动分享", bodyFont, bodyBrush, 80, 370);
        g.FillRoundedRectangle(new Drawing.SolidBrush(Drawing.Color.FromArgb(232, 243, 238)),
            new Drawing.Rectangle(80, 462, 1030, 70), 18);
        using var small = new Drawing.Font("Microsoft YaHei UI", 27f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        g.DrawString("Ctrl + Alt + S 截图    Ctrl + Alt + F 搜索", small, titleBrush, 108, 481);
        return bitmap;
    }

    private static Drawing.Bitmap CreatePosterBitmap()
    {
        var bitmap = new Drawing.Bitmap(900, 560, DrawingImaging.PixelFormat.Format32bppArgb);
        using var g = Drawing.Graphics.FromImage(bitmap);
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        using (var background = new Drawing2D.LinearGradientBrush(
                   new Drawing.Rectangle(0, 0, 900, 560),
                   Drawing.Color.FromArgb(21, 80, 81), Drawing.Color.FromArgb(48, 137, 124), 55f))
        {
            g.FillRectangle(background, 0, 0, 900, 560);
        }

        using (var glow = new Drawing.SolidBrush(Drawing.Color.FromArgb(38, 255, 220, 168)))
        {
            g.FillEllipse(glow, -110, -160, 560, 450);
            g.FillEllipse(new Drawing.SolidBrush(Drawing.Color.FromArgb(30, 255, 255, 255)), 620, 320, 390, 350);
        }

        using (var rope = new Drawing.Pen(Drawing.Color.FromArgb(255, 243, 217), 5f))
        {
            g.DrawBezier(rope, 55, 150, 280, 190, 560, 190, 845, 140);
        }

        using (var coral = new Drawing.SolidBrush(Drawing.Color.FromArgb(246, 145, 105)))
        using (var butter = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 215, 132)))
        using (var cream = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 244, 219)))
        using (var pegBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 242, 207)))
        using (var pegPen = new Drawing.Pen(Drawing.Color.FromArgb(150, 117, 62), 2f))
        {
            g.FillRoundedRectangle(coral, new Drawing.Rectangle(145, 180, 260, 285), 26);
            g.FillRoundedRectangle(butter, new Drawing.Rectangle(485, 190, 245, 250), 26);
            foreach (var x in new[] { 275, 607 })
            {
                g.FillRoundedRectangle(pegBrush, new Drawing.Rectangle(x - 11, 125, 22, 78), 9);
                g.DrawRoundedRectangle(pegPen, new Drawing.Rectangle(x - 11, 125, 22, 78), 9);
                g.DrawLine(pegPen, x, 154, x, 177);
            }

            g.FillEllipse(cream, new Drawing.Rectangle(226, 238, 63, 63));
            g.FillPolygon(cream, [new Drawing.Point(180, 416), new Drawing.Point(270, 294), new Drawing.Point(340, 392),
                new Drawing.Point(382, 338), new Drawing.Point(432, 416)]);
            using var linePen = new Drawing.Pen(Drawing.Color.FromArgb(155, 105, 60), 12f) { StartCap = Drawing2D.LineCap.Round, EndCap = Drawing2D.LineCap.Round };
            g.DrawLine(linePen, 528, 252, 692, 252);
            g.DrawLine(linePen, 528, 300, 650, 300);
            g.DrawLine(linePen, 528, 348, 616, 348);
        }

        using var font = new Drawing.Font("Microsoft YaHei UI", 34f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var brush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 246, 223));
        g.DrawString("先挂起来，再慢慢整理。", font, brush, 96, 490);
        return bitmap;
    }
}

internal static class DrawingExtensions
{
    public static void FillRoundedRectangle(this Drawing.Graphics graphics, Drawing.Brush brush, Drawing.Rectangle rect, int radius)
    {
        using var path = RoundedPath(rect, radius);
        graphics.FillPath(brush, path);
    }

    public static void DrawRoundedRectangle(this Drawing.Graphics graphics, Drawing.Pen pen, Drawing.Rectangle rect, int radius)
    {
        using var path = RoundedPath(rect, radius);
        graphics.DrawPath(pen, path);
    }

    private static Drawing2D.GraphicsPath RoundedPath(Drawing.Rectangle rect, int radius)
    {
        var path = new Drawing2D.GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
