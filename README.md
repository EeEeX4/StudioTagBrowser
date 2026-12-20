# StudioTagBrowser

**English** · [简体中文](README.zh-CN.md) · [日本語](README.ja.md) · [한국어](README.ko.md)

**Item browser for Koikatsu CharaStudio**　·　[Download 1.0.0](../../releases/latest)　·　[User guide](Manuals/English.txt)　·　[GPL-3.0](LICENSE)

> **KK is the primary build and test environment. KKS support is experimental and compatibility is not guaranteed.** For Koikatsu Sunshine, use the KKS build with KKSAPI and KKS BepisPlugins. Install only the build for your game. The shared annotations were prepared for KK and will cover only matching items in KKS.

Find props across your installed MODs, preview them and place them in a scene. Browse by category, author or MOD, or build your own collections. Browsing and search work offline.

![Furniture in the CharaStudio item browser](docs/screenshots/browse-en.png)

## Features

- Search original names, existing translations, aliases and tags. Combine terms with spaces and exclude a term with `-`.
- Save favorites, edit tags in batches and track new or updated items.
- Generate thumbnails locally. Open a larger preview or rotate a supported model in 3D.
- Switch the interface between English, Simplified Chinese, Japanese and Korean. Item names stay unchanged.

The download includes **57,315 shared annotations**. Coverage depends on your installed items. Some labels were AI-assisted and may need correction. The optional tagging manager supports local and cloud models. Review what will be sent before enabling cloud processing.

## Installation

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx), [KKAPI / KKSAPI](https://github.com/IllusionMods/IllusionModdingAPI) and [KK / KKS BepisPlugins](https://github.com/IllusionMods/BepisPlugins) including Sideloader and SharpZipLib.
2. Close Studio. Extract **KK** `StudioTagBrowser_KK_v1.0.0.zip` / **KKS** `StudioTagBrowser_KKS_v1.0.0.zip` and merge its `BepInEx` folder into the game directory.
3. Start CharaStudio and press **Ctrl+B** or click the TAG icon. Click **中文** in the top bar to change the default language. The tagging manager has its own selector.

The game, MODs, dependencies and extra thumbnail libraries are not included. Existing item images are used when available. For source builds, run `.\build.ps1 -Target KK -Game "D:\Koikatu"` / `.\build.ps1 -Target KKS -Game "D:\KKS"` on Windows with the dependencies installed. Adjust the path to your installation.

## Shortcuts

**Ctrl+F** focuses search. **Ctrl+click** combines filters. Double-click an item to place it, right-click for more actions or drag it onto a category to tag it.

## In Studio

Captured in CharaStudio with stock thumbnail support installed. Click an image for the full frame.

**Item details and categories**

![Item details and categories](docs/screenshots/details-en.png)

| On-demand HD preview | Interactive 3D viewer |
| --- | --- |
| ![On-demand HD preview](docs/screenshots/hd-en.png) | ![Interactive 3D viewer](docs/screenshots/model-en.png) |

## Acknowledgements

Special thanks to **ManlyMarco**, author of [QuickAccessBox](https://github.com/ManlyMarco/QuickAccessBox). Its search design informed this project. StudioTagBrowser also supports its local translation cache and thumbnail naming conventions. QuickAccessBox is optional.

Thanks to the BepInEx, KKAPI and BepisPlugins teams, MOD authors, translators and testers. See [third-party notices](THIRD_PARTY_NOTICES.md).

## License

Project code is licensed under [GNU GPL version 3 only](LICENSE). Third-party materials retain their respective rights.
