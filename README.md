# LiangYiLiang · 晾一晾

**把截图、复制的图片、文字和链接先挂在屏幕顶部的晾衣绳上，需要时再拿下来。**

[![GitHub stars](https://img.shields.io/github/stars/shenmingyan/LiangYiLiang?style=social)](https://github.com/shenmingyan/LiangYiLiang/stargazers)
[![Latest release](https://img.shields.io/github/v/release/shenmingyan/LiangYiLiang)](https://github.com/shenmingyan/LiangYiLiang/releases/latest)
![Platform](https://img.shields.io/badge/platform-Windows%2010%201809%2B%20%7C%2011-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
[![License](https://img.shields.io/badge/license-MIT-2ea44f)](LICENSE)

> [English](#english) · [下载最新版](https://github.com/shenmingyan/LiangYiLiang/releases/latest) · [问题反馈](https://github.com/shenmingyan/LiangYiLiang/issues)

![LiangYiLiang 晾衣绳界面](docs/screenshots/line.png)

一个为 Windows 做的原生小工具：截图和剪贴板内容不用再落到桌面或“最近文件”里，而是顺手挂在屏幕最上方，随用随拿。离线可用，没有账号，没有遥测。

## 下载与安装

**从 [Releases](https://github.com/shenmingyan/LiangYiLiang/releases/latest) 下载 `LiangYiLiang-Setup-0.4.2.exe`**（约 145 MB，自包含，不需要另外安装 .NET）。

1. 双击安装程序。未签名版本可能触发 SmartScreen：点“更多信息 → 仍要运行”。
2. 安装位置默认优先 D 盘或其他非 C 盘；**只有 C 盘时也能安装**，会使用当前用户的 `%LOCALAPPDATA%\Programs\LiangYiLiang`。也可以手动选择 C 盘或其他磁盘上的文件夹。
3. 安装完成后从桌面或开始菜单的 **LiangYiLiang** 启动。首次启动会短暂显示晾衣绳。
4. 卸载时如果勾选“同时删除我的晾衣绳记录和图片（不可恢复）”，安装目录里的截图、记录和放在该目录里的安装包都会被删除。**平时卸载请不要勾选它。**

**系统要求：** Windows x64，Windows 10 1809（内部版本 17763）及以上，或 Windows 11。开发与自动测试在 Windows 11 上完成；Windows 10 1809+ 是兼容目标，欢迎反馈实机结果。

也可以下载同一 Release 里的免安装 ZIP，解压到任意可写文件夹（C 盘也可以）后运行 `LiangYiLiang.exe`。

## 它是什么

把鼠标移到屏幕顶部边缘，一条细细的晾衣绳会滑出来：截图、复制的图片、文字和链接以卡片的形式挂在上面。要用时单击复制，或双击、拖拽、长按编辑。它像一个更顺手、更安静的截图/剪贴板中转站。

### 主要功能

- **顶部晾衣绳**：半隐藏、自动滑出/收起；其他应用全屏（游戏、视频、F11 浏览器等）时自动让位，不遮挡全屏体验。
- **截图与剪贴板**：`Ctrl+Alt+S` 框选截图；截图后自动挂绳、自动复制到剪贴板（可关闭）。复制的图片、文字、链接会按类型分别挂上，并支持独立开关。
- **连续截图**：晾衣绳展开时截图不会收起；截图画面会保留屏幕顶部正在显示的晾衣绳（想要干净截图可以先收起它）。
- **离线 OCR 搜索**：用 Windows 自带 OCR 识别截图里的文字，按文字、链接或类型搜索。
- **图片标注器**：矩形、椭圆、箭头、画笔、文字；裁剪支持自由、1:1、4:3、3:4、16:10、10:16、16:9、9:16、3:2、2:3 等比例，并可旋转、翻转、撤销。保存可以选择“生成新图片卡片（不改原图）”或“完成并覆盖原图”。
- **内置图片查看器**：上一张/下一张、缩放、适应窗口、100%、另存为、打印；点击“编辑”进入内置标注器。支持系统解码器能读的常见图片格式，GIF 和动态 WebP 可播放。
- **默认图片查看器入口**：托盘菜单“设为默认图片查看器”会注册所有支持的图片扩展名并打开 Windows 默认应用设置。Windows 对部分扩展名（例如 .png/.jpg）有系统保护，最后一步需在系统页面确认。
- **托盘菜单与设置**：浅色圆角菜单、按屏幕尺寸自适应、字体跟随 Windows 显示缩放与文字大小；勾选设置后菜单保持打开，可连续调整；开机自启、自定义快捷键。
- **数据跟着程序走**：`settings.json`、`line.json`、`Images`、`Logs`、`DragCache` 都放在安装文件夹里（若装在 C 盘则也在 C 盘该文件夹），默认不写入其他 AppData 位置。完全离线，不联网。

### 更多截图

| 托盘右键菜单 | 设置窗口 |
|:--:|:--:|
| ![托盘菜单](docs/screenshots/tray-menu.png) | ![设置窗口](docs/screenshots/settings.png) |

| 内置图片查看器 | 图片标注器 |
|:--:|:--:|
| ![图片查看器](docs/screenshots/image-viewer.png) | ![标注器](docs/screenshots/annotation.png) |

这些是真实 WPF 窗口的离屏渲染（部分使用测试数据），不是从别人的桌面截的图。

### 快捷操作

| 操作 | 效果 |
|:--|:--|
| 鼠标移到屏幕顶部边缘 | 滑出晾衣绳 |
| `Ctrl+Alt+T` | 显示 / 隐藏晾衣绳 |
| `Ctrl+Alt+S` | 区域截图，挂绳并自动复制 |
| `Ctrl+Alt+F` | 搜索 OCR 文字 / 文本 / 链接 |
| 单击卡片 | 复制 |
| 双击图片 | 打开内置标注器 |
| 按住卡片约 0.46 秒 | 图片标注，文本/链接编辑 |
| 右键图片卡片 | 复制、标注…、打开图片、打开截图文件夹、取下 |
| 鼠标停在截图卡片上 | 在屏幕中间显示该截图的真实预览（受“悬停时放大”控制） |

快捷键都可以在“设置 → 快捷键”中修改。

## 已知限制

- **平台**：目前只支持 Windows x64；Windows 10 1809 以下不在支持范围。开发机是 Windows 11，Windows 10 实机未经完整验收。
- **图片格式**：使用 Windows 自带的 WIC/WPF 解码器；能读的格式取决于系统已安装的解码器/扩展。本机验证了 PNG、JPEG、BMP、GIF、WebP、TIFF。动图播放支持 GIF 与动态 WebP；APNG 目前只显示第一帧，SVG/PSD 等不支持时会明确提示。
- **默认查看器**：Windows 10/11 的 UserChoice 由系统保护，任何程序都不能代写所有默认项；被保护的扩展名需在打开的 Windows 默认应用页面点一次“选择默认值”。
- **未签名**：没有代码签名证书，首次下载运行可能遇到 SmartScreen 提示。
- **通知音**：没有提示音；设置里也没有声音选项。
- **图片标注**：动图可以播放，但标注编辑器只处理静态图片。

## 从源码构建

需要 .NET 10 SDK（Windows Desktop）和 PowerShell 5.1+ / Windows。核心库目标是 `net10.0`；App 与 Installer 使用 `net10.0-windows10.0.19041.0`，最低平台版本为 `10.0.17763.0`（Windows 10 1809）。

```powershell
# 恢复并构建
dotnet build src\LiangYiLiang.App\LiangYiLiang.App.csproj -c Release

# 核心逻辑测试
dotnet run --project tests\LiangYiLiang.Tests\LiangYiLiang.Tests.csproj -c Release
```

本仓库的 PowerShell 脚本在存在工作区本地 `.dotnet` 时使用本地 SDK，否则回退到 PATH 中的 `dotnet`：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build.ps1
powershell -ExecutionPolicy Bypass -File scripts\test.ps1
```

生成发布包：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\make-installer.ps1 -Version 0.4.2
```

## 项目结构

| 路径 | 内容 |
|:--|:--|
| `src/LiangYiLiang.App` | WPF 界面、托盘/菜单、截图、标注器、图片查看器、设置与系统集成 |
| `src/LiangYiLiang.Core` | 数据模型、设置规范化、搜索、OCR 文本规范化、容量规则、存储 |
| `src/LiangYiLiang.Installer` | 安装向导（单文件自包含 EXE） |
| `tests/LiangYiLiang.Tests` | 无外部测试框架的控制台测试运行器 |
| `scripts/` | 构建、测试、发布与安装包脚本，图标生成脚本 |
| `reference/upstream/` | 上游 Tendedero 的只读参考源码（MIT） |
| `assets/` | 本项目的原创小衣服图标 |

## 来源与许可

本项目是 **Tendedero**（作者 [Alejandro Buján](https://alejandrobujan.com)）的**非官方 Windows 重写版**，与原作者没有隶属、合作或背书关系。参考的上游 fork：[shenmingyan/tendedero](https://github.com/shenmingyan/tendedero)。

源代码采用 MIT 许可；Tendedero 的名称与图标不在许可范围内，本项目使用独立名称 **LiangYiLiang / 晾一晾** 与原创图标。完整署名、上游参考版本及名称/图标说明见 [NOTICE.md](NOTICE.md)，许可证正文见 [LICENSE](LICENSE)。上游 Swift 参考源码保存在 `reference/upstream/`，校验记录见 `reference/UPSTREAM.md`。

**如果这个工具帮你省了点事，欢迎点个 Star ⭐，也欢迎在 Issues 里反馈你遇到的情况。**

---

## English

**LiangYiLiang** ("hang to dry") is a native Windows utility that turns screenshots, copied images, text and links into cards on a thin line at the top edge of your screen. It includes offline OCR search, a text/shape/crop annotator, a built-in image viewer, a system-default-viewer entry, configurable hotkeys, and automatic suppression while another app is fullscreen.

It is an unofficial Windows rewrite of [Tendedero](https://github.com/alejandrobujan/tendedero) by Alejandro Buján. The Windows code, Chinese UI, OCR/search, annotation editor and image viewer are independently implemented. Source is MIT-licensed; the Tendedero name and icon are not included. See [NOTICE.md](NOTICE.md) and [LICENSE](LICENSE).

Download the latest Windows x64 installer from [Releases](https://github.com/shenmingyan/LiangYiLiang/releases/latest). Windows 10 1809+ or Windows 11; .NET is bundled. The app is offline and has no telemetry. If it is useful, a ⭐ is appreciated.
