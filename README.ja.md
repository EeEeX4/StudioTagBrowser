# StudioTagBrowser

[English](README.md) · [简体中文](README.zh-CN.md) · **日本語** · [한국어](README.ko.md)

**コイカツ！ CharaStudio 用アイテムブラウザー**　·　[ダウンロード 1.0.0](../../releases/latest)　·　[使い方](Manuals/日本語.txt)　·　[GPL-3.0](LICENSE)

> **主なビルド・テスト環境は KK です。KKS 版は試験対応のため、互換性は保証しません。** コイカツ！サンシャインでは KKS 版と KKSAPI、KKS BepisPlugins を使用してください。両版を混在させないでください。KK 用の共有データは KKS で一致する項目にのみ適用されます。

分類・作者・MOD からアイテムを探し、プレビューを確認してシーンに配置できます。よく使う小物は自分で作成した分類にまとめられます。閲覧と検索はオフラインで利用できます。

![家具の一覧とサムネイル](docs/screenshots/browse-ja.png)

## 主な機能

- 原名、既存の翻訳名、別名、タグを検索。空白で複数の語を組み合わせ、`-` を付けた語を除外できます。
- お気に入りの登録、タグの一括編集、新規・更新アイテムの確認ができます。
- サムネイルをローカルで生成し、大きな画像や対応モデルの回転表示で細部を確認できます。
- 表示言語は日本語、英語、簡体字中国語、韓国語に対応。切り替えてもアイテム名は変わりません。

**57,315 件の共有タグ付けデータ**を同梱しています。利用できる範囲は導入済みのアイテムによって異なります。AI を使って作成したデータは手動で修正できます。任意のタグ管理ツールはローカルとクラウドのモデルに対応しています。クラウドの利用前に送信内容をご確認ください。

## 導入方法

1. [BepInEx 5](https://github.com/BepInEx/BepInEx)、[KKAPI / KKSAPI](https://github.com/IllusionMods/IllusionModdingAPI)、[KK / KKS BepisPlugins](https://github.com/IllusionMods/BepisPlugins)（Sideloader と SharpZipLib を含む）を導入します。
2. スタジオを終了し、**KK** `StudioTagBrowser_KK_v1.0.0.zip` / **KKS** `StudioTagBrowser_KKS_v1.0.0.zip` を展開します。中の `BepInEx` フォルダーをゲームのルートフォルダーに統合します。
3. CharaStudio を起動し、**Ctrl+B** または TAG アイコンで開きます。上部の「中文」から日本語に切り替えられます。タグ管理の言語は別途設定できます。

ゲーム本体、MOD、前提プラグイン、追加サムネイル集は含まれません。既存の画像があれば利用できます。ビルドする場合は前提環境を用意した Windows 上で、ゲームのパスを指定して `.\build.ps1 -Target KK -Game "D:\Koikatu"` / `.\build.ps1 -Target KKS -Game "D:\KKS"` を実行してください。

## 操作

**Ctrl+F** で検索欄に移動し、**Ctrl+クリック** で条件を組み合わせます。ダブルクリックで配置、右クリックでメニュー表示、分類へのドラッグでタグ付けができます。

## スタジオでの表示例

標準アイテム用のサムネイルを導入した環境で撮影しました。画像をクリックすると原寸で表示できます。

**アイテムの詳細と分類**

![アイテムの詳細と分類](docs/screenshots/details-ja.png)

| 必要なときだけ生成する高解像度プレビュー | 操作できる 3D ビューアー |
| --- | --- |
| ![必要なときだけ生成する高解像度プレビュー](docs/screenshots/hd-ja.png) | ![操作できる 3D ビューアー](docs/screenshots/model-ja.png) |

## 謝辞

[QuickAccessBox](https://github.com/ManlyMarco/QuickAccessBox) の作者 **ManlyMarco** 氏に深く感謝します。本プロジェクトは同プラグインの検索設計を参考にし、ローカル翻訳キャッシュとサムネイルの命名規則に対応しています。QuickAccessBox の導入は任意です。

BepInEx、KKAPI、BepisPlugins の開発チーム、MOD 作者、翻訳者、テスターの皆様にも感謝します。[第三者に関する表記](THIRD_PARTY_NOTICES.md)

## ライセンス

プロジェクトのコードには [GNU GPL バージョン 3](LICENSE)（GPL-3.0-only）を適用します。第三者の素材に関する権利は各権利者に帰属します。
