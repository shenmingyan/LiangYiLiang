# 上游参考源码记录

本目录是 [shenmingyan/tendedero](https://github.com/shenmingyan/tendedero) `main` 分支在 2026-12-20 的只读参考副本，用于对照原 macOS 应用的功能、交互、许可证与署名。它不是 Windows 版的可执行依赖。

- 仓库：https://github.com/shenmingyan/tendedero
- 上游原项目：https://github.com/alejandrobujan/tendedero（作者 Alejandro Buján）
- main 提交：`32a3e47187fdea7b2fd43b3ab5a913f0ed33724a`
- 提交时间：2026-10-18T01:12:48Z
- 参考版本树 SHA：`32a3e47187fdea7b2fd43b3ab5a913f0ed33724a`
- 许可证：MIT；名称与图标不包含在授权内（见 `reference/upstream/LICENSE` 与根目录 `LICENSE`）
- 获取方式：GitHub Contents API 逐文件读取（环境内 git/raw.githubusercontent 的 TLS 被重置，故使用 Python + api.github.com）。
- 已保存文件：39 个；全部 `Sources/Tendedero/*.swift`、全部 11 种语言本地化字符串、全部构建/打包/绘图脚本、主 README、中文 README、Package.swift 与 LICENSE。未保存 docs/images 中的图片以及其余语言的 README 译文。

## 核对结论

- 核心应用 Swift 源文件（17 个）与 README、许可证已逐文件阅读；打包、图标与 README 美术脚本也已阅读。
- 11 个 `.lproj/Localizable.strings` 的键与英文基准一致（每份 57 个键，无缺失、无多余；仅逐行阅读了英文与简体中文，其余语言做了键集合校验）。
- 上游 fork 本身只做“截图/复制图片挂绳”，没有文本/链接挂绳、剪贴板文本监听、OCR 或搜索；这些是本次 Windows 版本按用户需求新增的功能。

## 文件清单与 SHA-256

| 文件 | 字节 | SHA-256 |
|:--|--:|:--|
| `.gitignore` | 47 | `24d6615db104792af6a118bcaab9ee134722f51d63306e863fa971758cb66765` |
| `docs/i18n/README.zh-Hans.md` | 7563 | `bf7fca795eaada08e7d383321e00b88ef1a48a01b1452784cee4f047dae90f82` |
| `LICENSE` | 1579 | `7a1c1e644e9c6cf19afde4c3ca9e0952cbc9acb5d3a26954c69b6fa76eaa303b` |
| `Package.swift` | 383 | `1ec4afadf077db29c6fe8cf9327a2072f964735c1fdf8b5618969684f4e75f31` |
| `README.md` | 7499 | `91f53efe04f8012d86c4f1c384ac38f1c035d44f56827ff1167eefae9193930a` |
| `scripts/build-app.sh` | 4151 | `9c952bb2033e230ba5dd197e71b3591a75a9afd7cc6b0fb3899edd1515989cd7` |
| `scripts/check-strings.swift` | 2595 | `214964fb3d9e7d9db469ce628de12704bee29ecf226364d9fc8a620604a0ac10` |
| `scripts/make-dmg-background.swift` | 2506 | `f9eb749cf28a9d1e72561494814f8be6a783d23bd1f7900913ed0fe9d64aaceb` |
| `scripts/make-dmg.sh` | 4252 | `a6bf81839bc316b9bf47c048efe4c436d7379f30ff0e8b1839e51b8dc70dd655` |
| `scripts/make-icon.swift` | 7204 | `a84d8bfb6fd9e8b5e5d7b6bf948155b90f541d7d67a6cfc4c536eee4cdd1a77d` |
| `scripts/make-readme-art.swift` | 28430 | `fc855440c5de5ee4c38e9a62db7b507339c894a6e852378f94fcec2f39c8d1e8` |
| `Sources/Tendedero/AppDelegate.swift` | 35498 | `e4526d95ec512174893c150ed106539a4e1a592771cfa147cbb4c74f16b245ce` |
| `Sources/Tendedero/CaptureFlight.swift` | 9938 | `cd773d236ae3fd1837a66f256ad78948ca87f0d2d63837644c5399019890fc7d` |
| `Sources/Tendedero/ClipboardWatcher.swift` | 5113 | `cb157df74c7380368b526485254e22c3f23fe149ccf9c791139252f95c1c3d88` |
| `Sources/Tendedero/FullScreen.swift` | 2311 | `4a102ea7c26f6ab48c435c4531e21103933a304a575bb2b99ff95cd0aa5862f4` |
| `Sources/Tendedero/GrabArea.swift` | 10314 | `ff2d9c96f7cda57604dda52e231c5c85f8167185b7287b02ca0f476e963b1ba9` |
| `Sources/Tendedero/HotKey.swift` | 6711 | `736da0e5ea5cdb78f90b164c41f18044cd1cf1c907c575ce7097a588d3373e04` |
| `Sources/Tendedero/Inbox.swift` | 5703 | `824ceb83b6eb70f77caceae7f84b7aa775adaa3a910588fb02b99a6eb06934b0` |
| `Sources/Tendedero/Line.swift` | 15050 | `4440f395fd43c6289b46b987592733062d8dcd4e427792175774dfb1fb62bd5c` |
| `Sources/Tendedero/LinePanel.swift` | 2136 | `48352a4fb828399d700a46e648515f11cce1597ce42c1e156836b457a6cf0b79` |
| `Sources/Tendedero/LineView.swift` | 6062 | `2a6e515667ecc4877bebd72141ee3c4b340d2e5c332510a8a1cbafb0892990f8` |
| `Sources/Tendedero/Localization.swift` | 468 | `9ffbec9e4588c1442989b533d76f0590edd9a964f1e8d0475dd1c518ea5ed04d` |
| `Sources/Tendedero/main.swift` | 229 | `b7f30e2a3371f402f1f831e31857c94d1cd63eba3f69506fe8b9f05b35d25e8d` |
| `Sources/Tendedero/Markup.swift` | 4093 | `844c378fc0d1b7b8bbd42b74c22e010cb81e8b717810c669493eeb8125b28e90` |
| `Sources/Tendedero/PeggedView.swift` | 9461 | `03ee54f7d1144bfd5a3e7e13e32b49f10813d09dad7f6631626bce741b849bd1` |
| `Sources/Tendedero/QuickLook.swift` | 2420 | `ef8b3bcf7cf35d068e23d01d37a19e1b7396fac38a701e1d899925c961a5ea8d` |
| `Sources/Tendedero/Resources/az.lproj/Localizable.strings` | 3598 | `5e53228205d49e0300a4c262347767ce480fe2e6f744654229d647938cdda50b` |
| `Sources/Tendedero/Resources/en.lproj/Localizable.strings` | 3338 | `11ef9ccfc582a4f9ee3389d4479966424ffe045e38491f3e412375dc777b6937` |
| `Sources/Tendedero/Resources/es.lproj/Localizable.strings` | 3380 | `af1901732868712c7afdbf3e81745410de7489bd30e1f9a6b6688e408c01a363` |
| `Sources/Tendedero/Resources/fr.lproj/Localizable.strings` | 3572 | `1fcc932fe0f92be3776107b6008af78bb6808a308b25ce3c29c38b3d3a7913c6` |
| `Sources/Tendedero/Resources/gl.lproj/Localizable.strings` | 3333 | `c984c2272316413f9e4f1d625f07ff746096ff9a8c58be7de4d462c8c6c5264a` |
| `Sources/Tendedero/Resources/hi.lproj/Localizable.strings` | 5335 | `c91666aa2e4381709b3956d022b6a60958fc81453469d6a69f4cccd9956881eb` |
| `Sources/Tendedero/Resources/ja.lproj/Localizable.strings` | 3904 | `a73dd705e3bbf90be0492dcbc1bf45a1836a5394ddfdc53c13116e08d0c53b60` |
| `Sources/Tendedero/Resources/ko.lproj/Localizable.strings` | 3528 | `919fbd6833dabe3b5d94e05c0028b3aaafb98fb2992d14a077156a165ceb6253` |
| `Sources/Tendedero/Resources/pt-BR.lproj/Localizable.strings` | 3361 | `406f0f2c1961a5cc7034deee8ccf4fcff5369f1834d650587be371815de50d6c` |
| `Sources/Tendedero/Resources/tr.lproj/Localizable.strings` | 3312 | `66fa11ba1d7f4e97cc0c714136a830046d302ce864bd4f979b22256affb5d9f1` |
| `Sources/Tendedero/Resources/zh-Hans.lproj/Localizable.strings` | 3124 | `b029a2b090b552f89a799ae7c6802393dfcb33df9e34be027d21e9e808548897` |
| `Sources/Tendedero/ScreenshotWatcher.swift` | 8096 | `ca54debeb6d8616fec8dfbd418a5c64d57ea6d4db84115e69950b8c6baf5b2de` |
| `Sources/Tendedero/Trim.swift` | 4293 | `3479710c029f943a2f4bdb4bbe7bb602a34f2d23f74ecbc5e329f23810ddd6c6` |

## 许可证提醒

Tendedero 的 MIT 许可证只覆盖源码，不包含名称与图标。Windows 版以独立名称“LiangYiLiang”和自绘图标发布，详见根目录 `LICENSE`、`NOTICE.md`。
