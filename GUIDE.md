# HamType 使い方ガイド

[ダウンロード](README.md) · [ほかのアプリで使う](#ほかのアプリで使う) · [要注意語](#要注意語) · [更新と削除](#更新と削除) · [English](#english-quick-start)

## まず一文、試してみる

**Windows 11 x64** と **Windowsの日本語言語機能** が必要です。変換モデルと.NET 10は同梱しています。アカウント、APIキー、変換のためのネット接続は不要です。

1. [Windows版](README.md)のZIPを右クリックして **すべて展開**。中の `HamType`（同梱版は `HamType-KoeType`）フォルダで、ハムスターのアイコンの **`HamType.exe`** を開きます。ここまではインストール不要です。
2. 左下に「mmBERT-small · ローカル」と出たら、入力欄に **`hashi`** と打ちます。いったん「橋」と出ます。
3. **SpaceもEnterも押さずに** `wotsukattesobawotabeta` と続けます。「**箸**を使ってそばを食べた」に変わったら、`.` で句点を付け、**Enter** で確定します。

実際にキーを打って試してください。貼り付けた文章は変換しません。入力画面を閉じると文章は消えるので、残したいときは右下の「コピー」を使います。

**要注意語に登録していない言葉**も、入力中にWindowsの変換候補から文脈に合う表記を選びます。たとえば「しんど」なら、Spaceを押さずに次のように打ち分けられます。

| 入力 | 変換例 |
| --- | --- |
| `shindomoderu` | **深度**モデル |
| `jishinnoshindowohakaru` | 地震の**震度**を測る |
| `gakushuunoshindowokakuninsuru` | 学習の**進度**を確認する |

同じ文に「はし」が2回あっても、それぞれ表記を選びます。初期設定での例です。

> `kawanouenohashiwowatari,misedehashiwotsukattesobawotabeta.`<br>
> 川の上の**橋**を渡り、店で**箸**を使ってそばを食べた。

## ほかのアプリで使う

1. `HamType.exe` と同じフォルダの **`Install.cmd`** を実行し、Windowsの管理者確認を進めます。登録されるのはHamTypeのIMEです。
2. 文章を入力するアプリを開き、**Win + Space → HamType** を選びます。英数入力のままなら **半角/全角** を押します。
3. 元の入力方式に戻すときも **Win + Space** で選べます。

対象はWindowsのテキストサービス（TSF）に対応した64ビットのデスクトップアプリです。対応していない入力欄にはHamTypeの入力画面からコピーできます。

タスクバーの **ハムスターを右クリック** すると「設定」「要注意語」「入力画面を開く」が出ます。左クリックで入力画面が開きます。隣の **H** はWindowsの入力切り替えです。スタートメニューで `HamType` を検索しても開けます。

## 入力中のキー

| したいこと | キー |
| --- | --- |
| 「。」「？」を付ける | `.` `?` |
| 「！」を入力／「❗」に変換 | `!`（Shift + 1）／続けて Space |
| 「」を『』・【】に変換 | `[]` の直後に Space（`[`・`]` だけでも可） |
| 入力中の文を確定する | Enter |
| 日本語の途中に英大文字を入れる | Shift を押しながら英字 |
| 日本語と英数を切り替える | 半角/全角（英語配列は Alt + <kbd>&#96;</kbd>） |
| 英数にする／日本語に戻す | 無変換 / 変換、または 英数 / かな |
| 「、」を入れて続きも文脈に含める | `,` |
| 表記を変えずに候補を開く | ← で最後、→ で最初 |
| 前の候補／次の候補を選ぶ | ↑ / ↓（Shift + Space / Space でも選択） |
| 直す箇所を前後に移す | ← / →（Shift + Tab / Tab でも移動） |
| 助詞・単独数字を含む隣の文節まで選択範囲を広げる | Shift + ← / Shift + →（逆方向で縮小） |
| ひらがな／カタカナ／元の英字にする | F6 / F7 / F10 |
| 表示中の文字を1文字消す／未確定の文を取り消す | Backspace / Esc |

**文末の語を直す**：「して見た！」と出たら、**←** で「見た」に戻り、**↑ ↓** またはクリックで一覧の先頭にある「みた」を選びます。「してみた！」になったら **Enter** で確定します。「。」「？」「、」の直後も、記号を消さずに戻れます。

「。」「！」「？」を付けた文は **Enter** で確定します。そのまま次の文を打ち始めても、前の文が確定します。「、」のあとは同じ文として入力が続きます。

**びっくりマーク**：`!` の直後に **Space** で「❗」、続けて **↓** で「❕」「‼️」「⁉️」「!」を選べます。`びっくり`、`びっくりまーく`、`かんたんふ` の変換候補にもあります。

**括弧**：`[]`（`「」`）の直後に **Space** 1回で `『』`、もう1回で `【】` に変わります。**↑ / ↓** やクリックでも選べ、**Enter** で確定します。`[` だけや `]` だけでも同じ順で選べます。同じ未確定の文で `[` → **Space** 2回（`【`）→ `AI` → `]` と打つと `【AI】` のように種類が揃います。`(4.5)` は `（4.5）`、`[4.5]` の直後に **Space** 1回で `『4.5』`、2回で `【4.5】` になります。`「橋」` のように中身があっても、末尾で **Space** を押すと `『橋』` になります。`かっこ`、`にじゅうかっこ`、`にじゅうかぎかっこ`、`すみつきかっこ`、`すみかっこ` の読みからも選べます。

**数字の区切り**：`1,234` や `2026/12/27` の区切りは半角のまま残ります。`1,2,3` は `1、2、3`、`4.` は `4。` のままです。

**文の一部だけ直す**：`aoisantorenrakushiyou` と打って「青井さんと連絡しよう」と出たら、**←** で「しよう」、**→** で「青井」を選べます。変換する箇所が複数あるときは、**↑ / ↓**（**Shift + Space / Space**）も最初の1回は先頭の「青井」の候補を開くだけです。続けて **↓** を押すと「葵さんと連絡しよう」に変わります。候補をクリックしても選べます。

**→** を押すと「葵」→「連絡」→「しよう」→「葵」の順に移り、候補一覧も切り替わります。**←** は逆順です。別の箇所に移っても、選び直した表記は残ります。**Enter** で文全体を確定します。そのまま文字を打つと一覧が閉じ、文末から入力を続けられます。

**「ん」の次に「や・ゆ・よ」を打つ**：`gamennya` で「画面や」、`futannya` で「負担や」、`ippannyu-za-` で「一般ユーザー」、`gamennyori` で「画面より」になります。読みを指定するときは `n'ya` で「んや」、`n'nya` で「んにゃ」と打ち分けられます。

**反映と繁栄**：`hannei` と打つと「反映」、続けて **Space** を1回押すと「繁栄」になります。`hanneisuruto` で「反映すると」と入力できます。区切りを明示する `han'ei` も使えます。

**分かれた文節をまとめて変換する**：「東京」と「大学」に分かれたときは、**Shift + →** で「東京大学」全体を選び、**Space** や **↑ / ↓** で候補を選べます。そのまま続きを打つか、**Enter** で確定します。

未確定時に何も選んでいないときは、**Shift + →** で先頭から（先頭の2文節）、**Shift + ←** で末尾の2文節をまとめて選べます。文の途中では、**← / →** で文節を選び、**Shift + →** で次の助詞や単独数字も範囲の端に含められます（左側へ広げるなら **Shift + ←**）。同じ方向で範囲を広げ、逆方向で縮めます。範囲を広げる操作だけでは表記は変わりません。たとえば「角2」「角に」「核に」と変換されたときは、「角」や「核」を選んで **Shift + →** でまとめ、**Space** で「角煮」、**Enter** で確定できます。隣がないときもその1文節を選択し、確定しません。数字だけの入力やURLでは、入力先のアプリにキーを渡します。

**独立した1桁の数字をかなに直す**：未確定時に、日本語の文頭や文中で独立した1桁の半角・全角数字も **← / →** で単独選択できます。文頭なら **→** を1回、**Space** を1回、**Enter** で確定できます（例：「3から始まる」→「さんから始まる」）。選んだ状態で **↑** を1回押すとカタカナ、もう1回押すとひらがなになります。文字数が変わっても他の部分は変わりません。自動置換や、単独数字の修正の自動学習は行いません。複数桁・小数・日付・URLは個々の桁に分かれません。数字だけの入力では、これまでどおり入力先のアプリにキーを渡します。

**ひらがなとカタカナ**は、候補一覧の1行目と2行目です。「青井」のまま一覧を開くと、上から「あおい」「アオイ」「青井」と並びます。**↑** 1回で「アオイ」、もう1回で「あおい」を選べます。

**変換する箇所が1つのとき**は、`aoi` と打って「青い」と出たら、**↑**（**Shift + Space**）で「アオイ」、**↓**（**Space**）で「葵」を直接選べます。**← →** で一覧を開くと「青い」のままで、開いた後も左右では表記は変わりません。「青井」「蒼い」「碧い」などの候補は要注意語やWindowsの日本語辞書によって変わります。

入力前や確定後、数字やURLなど変換する箇所がないときは、入力先のアプリでいつもどおり **↑ ↓** を使えます。

**英大文字を入れる**：日本語入力のまま **Shift** を押しながら `A`、`I` と打つと「AI」が残ります。Shiftを離し、確定せずに `wotsukau` と続けると「AIを使う」になります。小文字の `ai` は「あい」と読み、`aishiteru` は「愛してる」に変換されます。

**英数に切り替えると、その時点で日本語が確定します。** 「葵」のあとで英数に切り替え、`hello` と打って日本語に戻し、`desu` と続けると「葵helloです」になります。切り替えの前にEnterを押す必要はありません。

**打ち間違いを直す**：変換中の「今日は天気」で **Backspace** を1回押すと、末尾の「き」が消えて「今日はてん」に戻ります。そのまま `shi` と打つと「今日は天使」に変わります。`tsu` の「つ」は1回で消え、子音を入力途中の `ts` なら `t` が残ります。

**単位と単に**：`tanni` で「単位」と「単に」を選べます。続けて打つと文脈に応じて変わります。「たんい」と読みを明示するには `tan'i` と打ちます。

**天賦の才**：本来の読みは「てんぷのさい」（`tenpunosai`）です。`tenbunosai` と打っても「天賦の才」に変換できます。**→** で「天賦」、もう一度 **→** で「才」を選び、それぞれの候補を変更できます。

`github`、`GitHub`、`github.com` はそのまま、`GitHubni` は「GitHubに」、`gittohabu` は「GitHub」になります。`https://` から始まるURLでも `.` はピリオドのままです。

## 要注意語

**Space・↑↓・クリックで候補を選び直して確定すると、その語を自動登録します。** たとえば「青井さんと連絡しよう」を「葵さんと連絡しよう」に直すと、読み `あおい` と表記 `青井、葵` が残ります。次からはHamTypeでもKoeTypeでも、文脈に合わせて選びます。

途中で通った候補、元に戻した語、確定前に消した語、Escで取り消した入力は登録しません。手動でまとめた複数文節、単独の1桁数字の修正、記号・絵文字、F6・F7・F10による文全体の切り替えも対象外です。登録した組は **要注意語** で編集・削除できます。

普段の候補にない方言、専門用語、固有名詞や、いつも決まった表記にしたい言葉を登録できます。入力画面の右上かタスクバーから **要注意語 → ＋ 追加** を開き、「読み」と「表記」を入力して **保存** します。次の入力から反映されます。

| 読み | 表記 | 動作 |
| --- | --- | --- |
| `はむたいぷ` | `HamType` | 表記を1つに固定 |
| `しんどもでる` | `DepthNet` | 専門用語を独自の表記に固定する例 |
| `こーでっくす` | `コーデックス、codex` | `ko-dekkususugoi.` → 「codexすごい。」 |
| `はし` | `橋、箸、端` | 文脈に合うものを選択（登録済み） |
| `github` | `github、GitHub` | 入力した大文字・小文字を保ち、Spaceで切り替え（登録済み） |

**設定 → 文脈に合う変換候補を自動で選ぶ** は最初からオンです。オフでもWindowsの通常変換、表記の固定、Spaceでの候補選択は使えます。手で選んだ表記はその文の続きを打っても保持されます。

同じWindowsユーザーで使うKoeTypeと要注意語を共有します。音声入力では、録音キーをもう一度押すと文が入力され、そのまま続きを打てます。対応する入力欄では、録音中や音声認識中に別のアプリや入力欄に移っても、録音開始時のカーソル位置や選択範囲に戻って入力します。元の位置を確認できないときは自動入力を見送り、結果をKoeTypeの「履歴」に残します。

直すときは、入力直後に **← →** で語を選び、**Space** や **↑ ↓** で表記を変えます。入力範囲を確認できない欄では再変換できません。続きを打つか **Enter** で確定した修正も、KoeTypeの履歴で **変換候補に登録** した組も、次の入力から候補になります。読みが空欄の組は、Windowsが出した表記やカタカナの読みで照合します。別の漢字が出るときは読みを指定できます。

「コーデックスというカタカナ語です。」のように読み方を話題にすると、カタカナを残します。製品名に大文字を使う場合は、要注意語の `codex` を `Codex` に変更してください。

## 変換の仕組みと保存場所

Windowsの日本語変換機能（`IFELanguage`）で文を区切り、最初の漢字を求めます。入力中に `TextConversionGenerator` でSpaceと同じ辞書を引き、KoeTypeと共通の **mmBERT-small** が、一般名詞や動詞・形容詞のうち漢字や送り仮名の形が合う候補を比べます。判断がつかないときは元の変換を残します。長い文は読み約72文字で区切ります。確定済みの文は書き換えません。

要注意語に「震度・深度」を登録していても、一般名詞の候補にはWindowsの「進度」も残ります。自動選択の結果が要注意語に書き込まれることはありません。

HamTypeは変換のために入力文を外部へ送信せず、入力履歴をファイルに保存しません。IMEでは `HamTypeHost.dll` が読み込んだ `HamTypeInput.*.dll` が、同じユーザーの `HamType.exe --engine` とPC内の名前付きパイプで通信します。設定は `%LOCALAPPDATA%\HamType\settings.json`、共通辞書は `%LOCALAPPDATA%\Hamster\Spelling.json` です。初回保存時に旧版の `HamType\words.json` と `KoeType\dictionary.json` の登録もまとめます。

## 更新と削除

新版が出ると、IMEだけで使っているときもWindowsの通知からGitHubの配布ページを開けます。通知を見逃したら **設定** を開いてください。セット版では、どちらかのアプリが新しくなるとセット版のあるページを案内します。

**設定 → 更新を確認** で今すぐ確認できます。**更新を自動で確認** は初期設定でオンです。利用中は1日1回、GitHubから[公開版の情報](https://raw.githubusercontent.com/hamster-poodle/KoeType/main/windows-updates.json)を取得します。接続できないときは1時間以上空けて再確認します。入力文や辞書は送りません。設定・公開版の情報・通知済みの版は `%LOCALAPPDATA%\Hamster\Updates` に保存します。インストールは手動です。

- **更新**：新版のZIPを別のフォルダに展開し、初回と同じ `Install.cmd` を実行します。アンインストールは不要です。辞書と設定は引き継がれます。
  - **Preview 8以前からの更新**：入力中の文を確定してから更新し、使いたいアプリで **Win + Space → HamType** を選び直します。
  - **Preview 9以降からの更新**：アプリを開いたまま次の入力から新版を使えます。変換中なら、その文を確定するか取り消すまで、今の候補から選べます。
- **削除**：Win + Spaceで別の入力方式に切り替え、HamTypeを閉じ、展開したフォルダの `Uninstall.cmd` を実行します。展開先を消した場合は[配布ZIP](README.md)を再度展開してください。使用中のファイルは再起動後に削除されることがあります。
- **入力画面だけ試した場合**：ウィンドウを閉じて展開したフォルダを削除します。
- **辞書と設定**：削除後も残ります。共通辞書から削除した組はKoeTypeでも使えなくなります。

## うまく動かないとき

- **日本語の言語機能が必要です**：Windowsの「設定 → 時刻と言語 → 言語と地域」で日本語を追加し、言語オプションの「基本の入力」と「Microsoft IME」を確認します。
- **辞書変換のみ**：ZIPをすべて展開し、`app` フォルダを `HamType.exe` と同じ場所に置きます。`VCRUNTIME140` や `MSVCP140` がない場合は、Microsoftの [Visual C++ x64 ランタイム](https://aka.ms/vs/17/release/vc_redist.x64.exe) をインストールして開き直します。
- **Win + Space に出ない**：`HamType.exe` だけでは登録されません。`Install.cmd` の完了と日本語の言語オプションのキーボード一覧を確認します。
- **起動時の警告**：配布版は未署名です。PowerShellで `Get-FileHash .\HamType-0.1.0-preview.26-Windows-x64.zip -Algorithm SHA256` を実行し、[単体版の配布ページ](https://github.com/hamster-poodle/HamType/releases/tag/v0.1.0-preview.26)の同名の `.sha256` と照合してください。セット版はファイル名を `HamType-KoeType-Windows-x64.zip` に替え、[KoeType Beta 22の配布ページ](https://github.com/hamster-poodle/KoeType/releases/tag/v1.0.1-beta.22)で照合します。

[不具合の報告](https://github.com/hamster-poodle/HamType/issues)には、バージョン、アプリ名、再現できる短い入力例と期待した変換結果を添えてください。

## ソースからビルド

Windows 11 x64、日本語言語機能、PowerShell 7、.NET 10 SDK、Visual Studio C++ x64 Build Tools、Windows SDKを使用します。共通ライブラリ `Hamster.Spelling` のある [KoeType](https://github.com/hamster-poodle/KoeType) と HamType を同じ親フォルダに配置してください。`prepare.ps1` はKoeTypeのビルド済みモデルか、指定した[リリース](https://github.com/hamster-poodle/HamType/releases)のZIPからモデル・トークナイザー・ライセンスを取得し、SHA-256を検証します。

```powershell
./build.ps1 -Assets ./HamType-0.1.0-preview.26-Windows-x64.zip -Test -Zip
# 2回目以降
./build.ps1 -Test
# 両アプリを同梱（KoeTypeのビルド環境も必要）
./build.ps1 -Test -Bundle
```

`app\` に実行ファイルを出力します。`-Test` は変換エンジン、WPFの入力・設定・要注意語、TSFのボタン、同じ文書での連続更新と削除を確認します。`-Zip` は配布ZIPとSHA-256を生成します。登録済みIMEは `./native/build.cmd installed-test` で、Windowsの実際のキー配信経路から日本語入力、1文字削除、英数との切り替えを確認できます。

更新確認のソースは隣の `KoeType/src/Desktop/WindowsUpdates.cs` を共有します。公開時は `KoeType/windows-updates.json` に両アプリの版と、セット版を置くリポジトリ名（`Bundle`）を指定します。単体版とセット版のZIP・SHA-256を公開し、リンクを確認してから `KoeType` の `main` に版情報を反映します。

本体は [MIT License](LICENSE) です。[同梱モデル・ライブラリのライセンス](THIRD_PARTY.md)もご覧ください。

## English quick start

HamType is a Japanese input method for **Windows 11 x64** with Japanese language features. [Download the Windows ZIP](README.md), extract everything, then open **HamType.exe** in the `HamType` folder. The editor works without installation. Type `hashi` (橋), then continue with `wotsukattesobawotabeta` **without pressing Space or Enter**. The first character changes to 箸 in 箸を使ってそばを食べた. Press `.` to add 。 and **Enter** to commit. Copy your text before closing the editor.

Press **←** to select the last clause or **→** to select the first. Either key opens the candidate list without changing the text. Use **← / →** or **Shift + Tab / Tab** to move between clauses. Press **↑ / ↓** (**Shift + Space / Space**) or click a spelling to change just that clause. **Enter** commits the whole sentence.

Type `hannei` for 反映, then press **Space** once for 繁栄. `hanneisuruto` converts to 反映すると. You can also type `han'ei` to mark the syllable boundary.

During composition with nothing selected, **Shift + →** starts from the beginning (first two clauses) and **Shift + ←** selects the last two. You can also select a clause with **← / →** and press **Shift + →** to expand right to include an adjacent particle or standalone digit at the edge, or **Shift + ←** to expand left; press the opposite direction to shrink it. Expanding alone does not change the spelling. If there is no adjacent clause, the single clause stays selected without committing. For example, if 東京 and 大学 are separate, you can select and convert 東京大学 as one word; for `角2`, `角に`, or `核に`, select `角` or `核`, press **Shift + →** to include the next part, press **Space** for `角煮`, and press **Enter** to commit. Manually combined clauses are not learned as words in the shared dictionary. For digits alone and URLs, the app handles the shortcut.

During composition, standalone single half-width or full-width digits at the start or middle of a Japanese sentence can also be selected individually with **← / →**. At the start of a sentence, press **→** once, **Space** once, and **Enter** to commit (for example, `3から始まる` → `さんから始まる`). Once selected, press **↑** once for katakana, or **↑** again for hiragana. The rest of the text stays unchanged even when the character count changes. Standalone single-digit edits are not replaced automatically or learned in the shared dictionary. Multi-digit numbers, decimals, dates, and URLs are not split into individual digits. For digits alone, key presses continue to pass through to the app.

After 。, ！, ？ or 、, press **←** to edit the preceding word without deleting the punctuation. For example, in して見た！, select 見た and click みた to get してみた！. Starting the next sentence after 。, ！ or ？ commits the previous one. A comma keeps the sentence open. Press **Space** immediately after `!` to choose an emoji.

Immediately after `[]` (「」), press **Space** once for 『』 or twice for 【】; **↑ / ↓** or click also work, and **Enter** commits. The same order works after `[` or `]` alone, or after filled brackets such as 「橋」. Typing `(4.5)` gives `（4.5）`; pressing **Space** after `[4.5]` gives `『4.5』` once or `【4.5】` twice. In the same composition, `[` + **Space** twice + `AI` + `]` produces 【AI】. You can also select brackets by reading `かっこ`, `にじゅうかっこ`, `にじゅうかぎかっこ`, `すみつきかっこ`, or `すみかっこ`.

Separators stay half-width in `1,234` and `2026/12/27`, while `1,2,3` still becomes `1、2、3` and `4.` becomes `4。`.

With several clauses, the first **↑** or **↓** opens the list for the first clause without changing its spelling. For example, type `aoisantorenrakushiyou` and press **↓** twice to change 青井さんと連絡しよう to 葵さんと連絡しよう. With a single word, **↑ / ↓** select the previous or next spelling immediately (`aoi`: 青い → アオイ or 葵). **← / →** leave a single word unchanged even when the list is open. Before typing, after committing, or when there is nothing to convert (such as digits or a URL), **↑ / ↓** work as usual in the app.

In Japanese mode, hold **Shift** while typing `A` and `I` to insert `AI`. Release Shift and type `wotsukau` to get `AIを使う` without pressing Enter. Lowercase `ai` still reads as あい, as in `aishiteru` → 愛してる.

Press **半角/全角** (US keyboard: Alt + <kbd>&#96;</kbd>) to commit the Japanese text and type directly in English. Press it again to resume Japanese after the English text. **Backspace** removes the last kana and reopens the final word: 今日は天気 → 今日はてん. Type `shi` to get 今日は天使. For `tanni`, choose 単位 or 単に, or keep typing to let the context decide.

For supported 64-bit desktop apps, run **Install.cmd** with administrator approval and select HamType with **Win + Space**. Right-click the hamster for settings or the word list.

If you use the bundle, KoeType remembers the cursor position or selection in supported text fields when recording starts. If you switch apps or fields during recording or transcription, it returns to the original position to insert the text. If it cannot verify that position, it skips insertion and keeps the result in **History**.

Use **設定** (Settings) to check for updates, open the release page or turn off daily checks. Only public version information is fetched from GitHub. No text or dictionary is sent. Installation is manual.

To update, extract the new ZIP to a separate folder and run **Install.cmd**. Keep your apps open. If upgrading from Preview 8 or earlier, commit any text before updating and select HamType again with **Win + Space** afterward. From Preview 9 onward, the new IME takes over on the next input after you commit or cancel the current composition.

To remove the IME, switch to another input method, close HamType and run **Uninstall.cmd**. Settings remain in `%LOCALAPPDATA%\HamType`. Words shared with KoeType remain in `%LOCALAPPDATA%\Hamster\Spelling.json`.

This preview is unsigned. Compare the archive's SHA-256 with the `.sha256` on the release page for [HamType alone](https://github.com/hamster-poodle/HamType/releases/tag/v0.1.0-preview.26) or [the bundle with KoeType Beta 22](https://github.com/hamster-poodle/KoeType/releases/tag/v1.0.1-beta.22). The model and .NET runtime are bundled. If the editor shows `辞書変換のみ`, check the [Visual C++ x64 runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe).
