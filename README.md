# HamType

ローマ字を打ち続けると、あとから打った言葉に合わせて未確定の漢字が変わる、Windows 用の日本語入力です。

- `hashi` → **橋**
- `hashiwotsukattesobawotabeta` → **箸**を使ってそばを食べた
- `kawanouenohashiwowatari,misedehashiwotsukattesobawotabeta.` → 川の上の**橋**を渡り、店で**箸**を使ってそばを食べた。

## 使い始める

Windows 11 x64 と Windows の日本語言語機能が必要です。ZIP はフォルダごと展開します。

- **すぐに書く**：`HamType.exe` を開き、入力欄にローマ字で打ちます。ウィンドウを閉じると文章は消えます。必要な文章は「コピー」で取り出せます。
- **ほかのアプリで使う**：`Install.cmd` を実行し、Windows の管理者確認後に **Win + Space → HamType**。英数入力の状態なら「半角/全角」で切り替えます。対象は Windows の TSF に対応する 64 ビットのデスクトップアプリです。登録を解除するときは、別の IME に切り替えて配布フォルダの `Uninstall.cmd` を実行します。

| 操作 | キー |
| --- | --- |
| 文章を確定して次の文へ | `.` `!` `?` または Enter |
| 読点を入れて、続きも文脈に含める | `,` |
| 要注意語の別の表記を選ぶ | Space / Shift + Space |
| 次の要注意語へ | Tab |
| ひらがな・カタカナ・元の英字にする | F6・F7・F10 |
| 1打戻す / 未確定の文を取り消す | Backspace / Esc |

## 要注意語

「要注意語」→「＋ 追加」で、読みと表記を入れて保存します。表記を **1つ** にすると、例えば `ようちゅういご` を常に「要注意語」にできます。**複数** なら `橋、箸、端` のように区切ります。次の入力から反映されます。

HamType の辞書は `%LOCALAPPDATA%\HamType\words.json` です。KoeType の `%LOCALAPPDATA%\KoeType\dictionary.json` にある表記グループも読み取ります。KoeType の辞書には書き込みません。

## 変換の仕組み

1. 打鍵と同時にローマ字をかなにし、Windows の日本語変換機能（`IFELanguage`）で単語の区切りと最初の漢字を求めます。
2. 登録した読みや表記に重なる箇所だけ、KoeType の表記選択ライブラリと **mmBERT-small** で各候補を採点します。入力が進むとその文を再評価します。短文や点差が小さい場合は最初の変換を残します。
3. 句点などで確定した文は書き換えません。長い文は読み約72文字で区切ります。モデルの初回読み込み中も入力と辞書変換ができます。

判定は端末内で完結します。入力中の文をファイルに記録しません。IME 版では `HamTypeTip.dll` と、同じユーザーの `HamType.exe --engine` がローカルの名前付きパイプで通信します。変換プロセスはアイドル時に終了します。

## 開発

PowerShell 7、.NET 10 SDK、Visual Studio C++ x64 Build Tools、Windows SDK を使用します。配布物の `Spelling.dll` と `models` は [KoeType](https://github.com/hamster-poodle/KoeType) の表記判定用です。`prepare.ps1` がハッシュを確認します。[第三者ライセンス](THIRD_PARTY.md)。

```powershell
# -KoeType には展開した HamType の配布フォルダも指定できます。
./build.ps1 -KoeType 'D:\path\to\extracted\HamType' -Test -Zip
```

`app\` に実行ファイルを出力します。`-Test` は変換エンジン、WPF 入力欄、Windows TSF のテスト文書を使って確認します。TSF 試験ではキーの配信先をテスト内で指定し、製品 DLL、変換プロセス、文書の編集・確定を通します。管理者権限が必要な OS 登録と個別アプリの互換性は別途確認が必要です。
