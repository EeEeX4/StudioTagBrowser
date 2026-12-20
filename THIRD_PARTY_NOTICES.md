# Third-party notices and acknowledgements

StudioTagBrowser 1.0.0 is an independent community plugin. Thanks to the following projects and their contributors.

## QuickAccessBox

Special thanks to **ManlyMarco** and the contributors to [QuickAccessBox](https://github.com/ManlyMarco/QuickAccessBox) ([GPL-3.0](https://github.com/ManlyMarco/QuickAccessBox#license)). We studied the search behavior and implementation of [version 3.4.1](https://github.com/ManlyMarco/QuickAccessBox/releases/tag/v3.4.1). Its search design informed our keyword matching and exclusion syntax.

StudioTagBrowser can read an existing local `KK_QuickAccessBox.cache` translation snapshot and recognizes QuickAccessBox thumbnail names, including the GUID-based filename suffix. The relevant code is in `BrowserCatalog.cs`, `BrowserSearch.cs`, `ItemPreviews.cs` and `StudioTagAI/core.py`. QuickAccessBox is optional. Its DLL, translation cache and thumbnail packs are not distributed here.

## Runtime and interoperability

| Project | Contribution |
| --- | --- |
| [BepInEx](https://github.com/BepInEx/BepInEx) | Plugin loader and configuration |
| [KKAPI and KKSAPI / Illusion Modding API](https://github.com/IllusionMods/IllusionModdingAPI) | Studio integration and translation support |
| [BepisPlugins](https://github.com/IllusionMods/BepisPlugins) | Sideloader and MOD resolution |
| [SharpZipLib](https://github.com/icsharpcode/SharpZipLib) | Reading compressed resources |
| [MessagePack for C#](https://github.com/Cysharp/MessagePack-CSharp) | Reading the optional translation cache |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) | Optional local inference for the tagging manager |

These components are provided separately. Consult the respective authors' terms for the versions you install. The download includes no game binaries, dependency DLLs, MOD archives, AI models or API credentials.

## Screenshots and data

The documentation shows StudioTagBrowser running in Koikatsu CharaStudio. A local QuickAccessBox stock thumbnail pack was installed for the demonstration. The screenshots illustrate the interface. They do not grant permission to redistribute game assets or third-party thumbnails.

Thank you to the original game developers, MOD authors, translators and community testers. Their names, artwork, models and other third-party materials remain subject to their respective rights. StudioTagBrowser's [GPL-3.0-only license](LICENSE) covers the project code. It does not relicense third-party content or imply endorsement.
