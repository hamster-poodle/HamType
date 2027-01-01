# HamType 0.1.0 Preview 25

**[HamType単体版（x64・ZIP）](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.25/HamType-0.1.0-preview.25-Windows-x64.zip)** · [SHA-256](https://github.com/hamster-poodle/HamType/releases/download/v0.1.0-preview.25/HamType-0.1.0-preview.25-Windows-x64.zip.sha256)

**[HamType Preview 25 ＋ KoeType Beta 20 セット版](https://github.com/hamster-poodle/KoeType/releases/download/v1.0.1-beta.20/HamType-KoeType-Windows-x64.zip)** · [SHA-256](https://github.com/hamster-poodle/KoeType/releases/download/v1.0.1-beta.20/HamType-KoeType-Windows-x64.zip.sha256)

## 助詞や単独数字までまとめて範囲変換

未確定時に **← / →** で文節を選び、**Shift + →** で次の助詞や単独数字も範囲の端に含められます（左側へ広げるなら **Shift + ←**、逆方向で縮小）。**Shift + →** は先頭からも開始できます。

- たとえば「角2」「角に」「核に」と変換されたときは、「角」や「核」を選んで **Shift + →** でまとめ、**Space** で「角煮」、**Enter** で確定できます
- 範囲を広げる操作だけでは表記は変わりません
- まとめて変換した部分は個人辞書（要注意語）に自動登録されません
- 数字だけの入力やURLでは、入力先のアプリにキーを渡します

## 数字・小数の括弧入力と変換

日本語入力で `(4.5)` と打つと `（4.5）` になります。`[4.5]` の直後に **Space** 1回で `『4.5』`、2回で `【4.5】` に変換でき、**↑ / ↓** やクリックでも選べ、**Enter** で確定します。

- `[]`（`「」`）、`[` だけ、`]` だけでも同じ順で選べます
- 同じ未確定の文で `[` → **Space** 2回（`【`）→ `AI` → `]` と打つと `【AI】` のように種類が揃います
- 中身のある `「橋」` の末尾で **Space** を押しても `『橋』` になります
- `かっこ`、`にじゅうかっこ`、`にじゅうかぎかっこ`、`すみつきかっこ`、`すみかっこ` の読みからも選べます
- `1,234` や `2026/12/27` の区切りは半角のまま残ります（`1,2,3` → `1、2、3`、`4.` → `4。` は維持）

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

[使い方・動作環境](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.25/GUIDE.md) · [English](https://github.com/hamster-poodle/HamType/blob/v0.1.0-preview.25/GUIDE.md#english-quick-start) · [不具合の報告](https://github.com/hamster-poodle/HamType/issues)
