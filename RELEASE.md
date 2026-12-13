# HamType 0.1.0 Preview 4

「はし」と打って「橋」と出ても、そのまま続きを打ってみてください。「そばを食べた」まで書くと、最初の「橋」が「箸」に変わります。HamTypeは、変換のたびに手を止めずに書ける、Windows用の日本語入力です。

**[Windows版をダウンロード（x64・ZIP）](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.4/HamType-0.1.0-preview.4-Windows-x64.zip)** · [SHA-256](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.4/HamType-0.1.0-preview.4-Windows-x64.zip.sha256)

Windows 11 x64と日本語言語機能が必要です。変換モデルと.NET 10を同梱しています。未署名のプレビュー版のため、Windowsが警告を表示することがあります。`Source code` は開発用です。

## インストールせずに試す

1. ZIPを「すべて展開」し、`HamType` フォルダの **`HamType.exe`** を開きます。
2. `hashi` と打って「橋」が出たら、**確定せずに** `wotsukattesobawotabeta` と続けます。
3. 「**箸**を使ってそばを食べた」に変わったら `.` で確定。`github` や `GitHubni` も試せます。

## いつものアプリで使う

**`Install.cmd`** を実行し、管理者確認のあと **Win + Space → HamType** を選びます。タスクバーのハムスターを右クリックすると、設定や要注意語を開けます。対応するのはTSFを利用する64ビットのデスクトップアプリです。

**更新**は新版を別のフォルダに展開して `Install.cmd`、**削除**は別の入力方式に切り替えてから `Uninstall.cmd` を実行します。設定と辞書は残ります。

今回から、展開したフォルダを開くとすぐに `HamType.exe` と「はじめに.txt」が見つかります。使用中のIMEファイルがある場合の削除と再インストールを改善し、ONNX Runtimeの利用統計を無効にしました。

[使い方・動作環境](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.4/GUIDE.md) · [English](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.4/GUIDE.md#english-quick-start) · [不具合の報告](https://github.com/hamster-poodle/HamType/issues)
