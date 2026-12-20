# StudioTagBrowser

[English](README.md) · **简体中文** · [日本語](README.ja.md) · [한국어](README.ko.md)

**恋活 CharaStudio 工作室道具浏览器**　·　[下载 1.0.0](../../releases/latest)　·　[GPL-3.0](LICENSE)

> **本项目以 KK 为主要编译和测试环境。KKS 版为实验性适配，不保证兼容性。** 恋活 Sunshine 请使用 KKS 版，并安装 KKSAPI 和 KKS BepisPlugins。两个版本请勿混装。共享标注基于 KK 制作，在 KKS 中仅对匹配的道具生效。

按分类、作者或 MOD 查找道具，预览后直接放入场景。也可以把常用道具整理到自建分类里。日常浏览和搜索均可离线使用。

![工作室家具分类与缩略图](docs/screenshots/browse-zh-CN.png)

## 主要功能

- 搜索原名、已有译名、别名和标签。空格组合多个关键词，用 `-` 排除不需要的词。
- 收藏常用道具，批量编辑标签，查看新增和更新提醒。
- 在本机生成缩略图。打开大图查看细节，或旋转查看支持 3D 预览的模型。
- 界面支持简体中文、英语、日语和韩语。切换语言不会改动道具名称。

配布包附带 **57,315 条共享标注**，实际覆盖范围取决于已安装的道具。部分标注由 AI 辅助生成，可自行纠正。可选的标注管理器支持本地和云端模型，启用云端任务前请核对发送范围。

## 安装

1. 安装 [BepInEx 5](https://github.com/BepInEx/BepInEx)、[KKAPI / KKSAPI](https://github.com/IllusionMods/IllusionModdingAPI) 和 [KK / KKS BepisPlugins](https://github.com/IllusionMods/BepisPlugins)，确保包含 Sideloader 和 SharpZipLib。
2. 关闭工作室，解压 **KK** `StudioTagBrowser_KK_v1.0.0.zip` / **KKS** `StudioTagBrowser_KKS_v1.0.0.zip`，将其中的 `BepInEx` 文件夹合并到游戏根目录。
3. 启动 CharaStudio，按 **Ctrl+B** 或点击 TAG 图标。点击顶部的「中文」可以切换语言。标注管理器在页顶单独设置语言。

配布包不含游戏、MOD、前置依赖或额外缩略图库。已有图片可直接使用。自行编译时，在已安装依赖的 Windows 系统中运行 `.\build.ps1 -Target KK -Game "D:\Koikatu"` / `.\build.ps1 -Target KKS -Game "D:\KKS"`，将路径换成游戏目录。

## 常用操作

**Ctrl+F** 聚焦搜索框，**Ctrl+单击** 组合筛选条件。双击道具放入场景，右键查看更多操作，拖到分类上即可打标。详见[使用说明](Manuals/简体中文.txt)。

## 工作室实拍

截图环境已安装原版道具缩略图支持，点击图片可查看原图。

| 用「椅子」搜索道具 | 道具详情与分类 |
| --- | --- |
| ![用「椅子」搜索道具](docs/screenshots/search-zh-CN.png) | ![道具详情与分类](docs/screenshots/details-zh-CN.png) |
| 按需生成高清预览 | 交互式 3D 模型查看 |
| ![按需生成高清预览](docs/screenshots/hd-zh-CN.png) | ![交互式 3D 模型查看](docs/screenshots/model-zh-CN.png) |

## 致谢

特别感谢 [QuickAccessBox](https://github.com/ManlyMarco/QuickAccessBox) 原作者 **ManlyMarco**。本项目参考了该插件的搜索设计，并兼容其本地翻译缓存和缩略图命名规则。无需安装 QuickAccessBox 即可使用本插件。

感谢 BepInEx、KKAPI、BepisPlugins 开发团队，以及各位 MOD 作者、翻译者和测试者。详见[第三方致谢声明](THIRD_PARTY_NOTICES.md)。

## 许可证

项目代码采用 [GNU GPL 第 3 版](LICENSE)（GPL-3.0-only）。第三方素材的相关权利归各自权利人所有。
