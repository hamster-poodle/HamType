# HamType 0.1.0 Preview 14

- KoeType Beta 11と変換候補の操作をそろえました。**← →** で語を移動し、**↑ ↓** で縦の一覧から表記を選びます。1語のときも左右で表記は変わりません。
- 一覧を開く前から **↑**（**Shift + Space**）と **↓**（**Space**）を使えます。複数の語があるときは先頭の語を選びます。1語ならすぐに候補が変わります。
- 例：`aoi` と打って「青い」と出たら、**↑** で「アオイ」、もう一度 **↑** で「あおい」を選べます。候補をクリックして、そのまま入力を続けることもできます。

**[音声入力も使えるセット版（HamType ＋ KoeType）](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.14/HamType-KoeType-Windows-x64.zip)** · [SHA-256](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.14/HamType-KoeType-Windows-x64.zip.sha256)

音声入力は展開したフォルダの `KoeType.exe` で使えます。録音キーは設定で変更できます。音声入力だけなら `Install.cmd` は不要です。

**いつものアプリを開いたまま、HamTypeを更新できます。** 新版のZIPを別のフォルダに展開し、初回と同じ **`Install.cmd`** を実行してください。アンインストールは不要で、辞書と設定も引き継ぎます。

- **Preview 8以前から更新するとき**は、先に入力中の文を確定します。更新後、使いたいアプリで **Win + Space → HamType** を選び直してください。
- **Preview 9から先の更新**では、候補を選んでいる途中でも、その文を確定または取り消した後、次の入力から自動で新版に切り替わります。英数モードなら英数のままです。

**[HamType単体版（x64・ZIP）](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.14/HamType-0.1.0-preview.14-Windows-x64.zip)** · [SHA-256](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.14/HamType-0.1.0-preview.14-Windows-x64.zip.sha256)

Windows 11 x64と日本語言語機能が必要です。変換モデルと.NET 10を同梱しています。未署名のプレビュー版のため、Windowsが警告を表示することがあります。`Source code` は開発用です。

## インストールせずに試す

1. ZIPを「すべて展開」し、`HamType` フォルダの **`HamType.exe`** を開きます。
2. `hashi` と打って「橋」が出たら、**確定せずに** `wotsukattesobawotabeta` と続けます。
3. 「**箸**を使ってそばを食べた」に変わったら `.` で確定。`github` や `GitHubni` も試せます。

## いつものアプリで使う

**`Install.cmd`** を実行し、管理者確認のあと **Win + Space → HamType** を選びます。タスクバーのハムスターを右クリックすると、設定や要注意語を開けます。対応するのはTSFを利用する64ビットのデスクトップアプリです。

**削除**は別の入力方式に切り替えてから `Uninstall.cmd` を実行します。設定と辞書は残ります。

[使い方・動作環境](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.14/GUIDE.md) · [English](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.14/GUIDE.md#english-quick-start) · [不具合の報告](https://github.com/hamster-poodle/HamType/issues)
