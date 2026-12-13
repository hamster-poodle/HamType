# HamType 0.1.0 Preview 6

`aoi` と打つと「青い」。人の名前なら、**Space** で「葵」や「青井」を選べます。「かみ」も「紙」「神」「髪」などに変換できます。要注意語への登録は不要です。**Shift + Space** で前の候補に戻り、**Tab** で次の文節に移ります。候補と順序はWindowsの日本語辞書によって変わります。

**日本語 → 英数 → 日本語** と切り替えたとき、変換中の日本語が残って英字の前に続きを挿入してしまう問題を修正しました。「葵」→ `hello` →「です」と入力すると「葵helloです」になります。

**[Windows版をダウンロード（x64・ZIP）](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.6/HamType-0.1.0-preview.6-Windows-x64.zip)** · [SHA-256](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.6/HamType-0.1.0-preview.6-Windows-x64.zip.sha256)

Windows 11 x64と日本語言語機能が必要です。変換モデルと.NET 10を同梱しています。未署名のプレビュー版のため、Windowsが警告を表示することがあります。`Source code` は開発用です。

## インストールせずに試す

1. ZIPを「すべて展開」し、`HamType` フォルダの **`HamType.exe`** を開きます。
2. `hashi` と打って「橋」が出たら、**確定せずに** `wotsukattesobawotabeta` と続けます。
3. 「**箸**を使ってそばを食べた」に変わったら `.` で確定。`github` や `GitHubni` も試せます。

## いつものアプリで使う

**`Install.cmd`** を実行し、管理者確認のあと **Win + Space → HamType** を選びます。タスクバーのハムスターを右クリックすると、設定や要注意語を開けます。対応するのはTSFを利用する64ビットのデスクトップアプリです。

**更新**は新版を別のフォルダに展開して `Install.cmd` を実行します。旧版が残ることがあるため、更新前から開いていたアプリは作業を保存してから完全に終了し、開き直してください。**削除**は別の入力方式に切り替えてから `Uninstall.cmd` を実行します。設定と辞書は残ります。

[使い方・動作環境](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.6/GUIDE.md) · [English](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.6/GUIDE.md#english-quick-start) · [不具合の報告](https://github.com/hamster-poodle/HamType/issues)
