# 署名与许可说明

“LiangYiLiang”（英文标识 `LiangYiLiang`）是 **Tendedero** 的非官方 Windows 原生重写版本，与原作者没有隶属、合作或背书关系。

## 原项目

- 名称：Tendedero
- 作者：Alejandro Buján
- 作者网站：https://alejandrobujan.com
- 原项目：https://github.com/alejandrobujan/tendedero
- 本次参考的 fork：https://github.com/shenmingyan/tendedero
- 参考版本：`main` 分支，Git tree `32a3e47187fdea7b2fd43b3ab5a913f0ed33724a`（2026-10-18 最后推送）
- 许可证：MIT（见根目录 [LICENSE](LICENSE)）

原项目的 Swift/AppKit/SwiftUI 源码、界面语言与交互设计是本次 Windows 重写的参考。上游源码副本保存在 `reference/upstream/`；参考归档的下载时间与校验信息见 `reference/UPSTREAM.md`。

## 名称与图标

Tendedero 的 MIT 许可证仅覆盖源码，**不包含 Tendedero 名称与图标**。因此本重写版本：

- 使用独立名称 LiangYiLiang；
- 使用 `scripts/make-assets.py` 以代码绘制的原创小衣服（T 恤）图标，不复制上游图标、插画或 README 图片；
- 在界面“关于”、README 与分发目录的 `NOTICE.md` 中明确标注来源与作者；
- 保留上游 MIT 许可证正文以及名称/图标限制说明，不做与原作者存在背书的暗示。

## Windows 实现

Windows 原生实现使用 C#、WPF、Windows Forms（仅托盘图标、屏幕与选区浮层）和 Windows 自带的 WinRT OCR（`Windows.Media.Ocr`）。新增的剪贴板文本/链接、OCR 搜索、区域截图、标注编辑器、设置窗口与所有 Windows 界面代码均为本项目独立实现。

使用的微软组件（.NET 运行时、Windows Desktop 运行时、Windows SDK 投影）适用其各自许可证。自包含发布产物在 `THIRD-PARTY-LICENSES` 目录中包含 .NET Foundation 的 MIT 许可证文本与 `ThirdPartyNotices.txt`；相应源文件也保存在本仓库的 `third_party/dotnet/`。Windows SDK 投影包的许可信息见 NuGet 包 `Microsoft.Windows.SDK.NET.Ref` 及其发布方条款。
