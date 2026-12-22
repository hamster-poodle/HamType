# HamType 0.1.0 Preview 21

**[HamType単体版（x64・ZIP）](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.21/HamType-0.1.0-preview.21-Windows-x64.zip)** · [SHA-256](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.21/HamType-0.1.0-preview.21-Windows-x64.zip.sha256)

**[音声入力も使えるセット版（HamType Preview 21 ＋ KoeType Beta 14）](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.21/HamType-KoeType-Windows-x64.zip)** · [SHA-256](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.21/HamType-KoeType-Windows-x64.zip.sha256)

## 「明日今日」の連続入力時の誤表示を修正

「あしたきょうよりも〜」と続けて入力した際、途中の「きょう」が接尾語「協」として扱われて前の「明日」と結合し、「明日協よりも〜」と誤表示される問題を修正しました。

- `ashitakyouyorimosukininareru` と続けて「明日今日よりも好きになれる」と打てます。
- 「明日」と「今日」を個別に選択できます。

## 変換中の Shift + ← / → で確定されてしまう問題を修正

`hannei` が「反映」の1文節にまとまったときや、読点があって範囲を広げられないときも、その文節を選択したまま確定しません。数字だけの入力やURLでは、引き続き入力先のアプリにキーを渡します。

`hannei` と打つと「反映」、続けて **Space** を1回押すと「繁栄」になります。`hanneisuruto` で「反映すると」と入力できます。区切りを明示する `han'ei` も使えます。

変換中に **← / →** で片方を選んだあと、**Shift + ← / →** で隣まで範囲を広げ、逆方向で縮められます。何も選んでいないときは **Shift + →** で先頭の2文節、**Shift + ←** で末尾の2文節をまとめて選べます。

## 新版をWindowsの通知でお知らせ

次の更新が出ると通知から配布ページを開けます。IMEだけで使っていても通知が届きます。見逃したら **設定** を開いてください。セット版では、どちらかのアプリが新しくなったときにセット版を案内します。

利用中は1日1回、GitHubで公開版を確認します。**設定 → 更新を自動で確認** でオフにできます。入力文や辞書は送りません。自動インストールやアプリの自動終了はありません。

音声入力は展開したフォルダの `KoeType.exe` で使えます。録音キーは設定で変更できます。音声入力だけなら `Install.cmd` は不要です。

**いつものアプリを開いたまま、HamTypeを更新できます。** 新版のZIPを別のフォルダに展開し、初回と同じ **`Install.cmd`** を実行してください。アンインストールは不要で、辞書と設定も引き継ぎます。

- **Preview 8以前から更新するとき**は、先に入力中の文を確定します。更新後、使いたいアプリで **Win + Space → HamType** を選び直してください。
- **Preview 9から先の更新**では、候補を選んでいる途中でも、その文を確定または取り消した後、次の入力から自動で新版に切り替わります。英数モードなら英数のままです。

Windows 11 x64と日本語言語機能が必要です。変換モデルと.NET 10を同梱しています。未署名のプレビュー版のため、Windowsが警告を表示することがあります。`Source code` は開発用です。

## インストールせずに試す

1. ZIPを「すべて展開」し、`HamType` フォルダの **`HamType.exe`** を開きます。
2. `hashi` と打って「橋」が出たら、**確定せずに** `wotsukattesobawotabeta` と続けます。
3. 「**箸**を使ってそばを食べた」に変わったら `.` で句点を付け、**Enter** で確定します。`github` や `GitHubni` も試せます。

## いつものアプリで使う

**`Install.cmd`** を実行し、管理者確認のあと **Win + Space → HamType** を選びます。タスクバーのハムスターを右クリックすると、設定や要注意語を開けます。対応するのはTSFを利用する64ビットのデスクトップアプリです。

**削除**は別の入力方式に切り替えてから `Uninstall.cmd` を実行します。設定と辞書は残ります。

[使い方・動作環境](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.21/GUIDE.md) · [English](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.21/GUIDE.md#english-quick-start) · [不具合の報告](https://github.com/hamster-poodle/HamType/issues)
