using HamType;
using Hamster.Spelling;
using System.Diagnostics;
using System.Text;

Console.OutputEncoding = Encoding.UTF8;
static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}
foreach (var (raw, kana) in new[] {
    ("konnichiha","こんにちは"), ("shuppatsu","しゅっぱつ"), ("hinnyuu","ひんにゅう"),
    ("gamennya","がめんや"), ("ippannyu-za-","いっぱんゆーざー"), ("gamennyori","がめんより"),
    ("gohannya","ごはんや"), ("ippannyu-","いっぱんゆー"), ("shinbunnyu-su","しんぶんにゅーす"),
    ("konnyaku","こんにゃく"), ("hannya","はんにゃ"), ("nyanyunyo","にゃにゅにょ"),
    ("gamen'nya","がめんにゃ"), ("gamennnya","がめんにゃ"), ("ippan'yu-za-","いっぱんゆーざー"),
    ("ippan'nyu-za-","いっぱんにゅーざー"), ("nnyi","んにぃ"), ("nnye","んにぇ"),
    ("shin'you","しんよう"), ("keikenn","けいけん"), ("kon'ya","こんや"),
    ("kanji","かんじ"), ("maccha","まっちゃ"), ("dhi-suku","でぃーすく"),
    ("happyou","はっぴょう"), ("ryokou","りょこう"), ("gakkou","がっこう"),
    ("ai","あい"), ("AI","AI"), ("N","N"), ("K","K"), ("kanAIwo","かんAIを"),
    ("nnAI","んAI"), ("nN","んN"), ("kA","kA"), ("shI","shI"), ("kKa","kKあ"),
    ("tCha","tCは"), ("(AI)~","（AI）〜")
})
{
    var expected = new Reading(kana, "");
    Check(Romaji.Parse(raw) == expected && Romaji.Parse(raw, true) == expected, raw);
}
Check(Romaji.Parse("AIw") == new Reading("AI", "w"), "Only the lowercase consonant should be pending");
Check(Romaji.Parse("gamenny") == new Reading("がめん", "y"), "The second n belongs to ん");

var temp = Directory.CreateTempSubdirectory("HamType-test-");
try
{
    string local = Path.Combine(temp.FullName,"test.json");
    WordBook.Save(local, WordBook.Examples);
    using var engine = new Converter(new WordBook(local), Path.GetFullPath(args[0]));
    Check(await engine.Ready, $"Missing Windows IME ({engine.HasJapanese}) or model ({engine.HasModel})");
    using var session = new Composer(engine);

    async Task<Update> Settle(Update state, Composer? owner = null)
    {
        long deadline = Environment.TickCount64 + 4000;
        string output = state.Commit;
        while (state.Pending && Environment.TickCount64 < deadline)
        {
            await Task.Delay(2);
            state = (owner ?? session).Step(Composer.Poll);
            output += state.Commit;
        }
        Check(!state.Pending, "Unfinished conversion");
        return state with { Commit = output };
    }
    async Task<Update> Type(string keys)
    {
        var result = session.Step(Composer.Poll);
        string output = result.Commit;
        foreach (var key in keys)
        {
            result = session.Step(key);
            output += result.Commit;
        }
        return await Settle(result with { Commit = output });
    }

    foreach (var (raw, expected, rated) in new[] {
        ("kyouhaiitennkidesu", "今日はいい天気です", false),
        ("youchuuigowotourokusuru", "要注意語を登録する", false),
        ("kawanouenohashiwowatari,misedehashiwotsukattesobawotabeta",
         "川の上の橋を渡り、店で箸を使ってそばを食べた", true),
        ("konoraiburarinoshiyouwokakuninshitekara,jissainokaihatsudeshiyoushimasu",
         "このライブラリの仕様を確認してから、実際の開発で使用します", true)
    })
    {
        var kana = Romaji.Parse(raw, true).Kana;
        var result = await engine.ConvertAsync(kana);
        Console.WriteLine($"{kana} → {result.Text} [mmBERT: {result.Ranked}]");
        Check(result.Text == expected && result.Ranked == rated, "Unexpected conversion");
        var live = await Type(raw);
        Check(live.Live == expected, $"Live: {live.Live}");
        var punctuated = await Type(".");
        Check(punctuated.Commit == "" && punctuated.Live == expected + "。" && session.Active && !session.Submitted,
            "A period must leave the sentence editable");
        Check((await Type("\r")).Commit == punctuated.Live, "Enter after punctuation");
    }
    var unit = await Type("tanni");
    Check(unit.Live == "単位" && unit.Options.Contains("単に"), "Missing alternate reading");
    Check((await Type(" ")).Live == "単に" && !session.HasLiveCorrections, "Different readings must not train speech");
    Check((await Type("\r")).Commit == "単に", "Manual alternate");
    await Type("tanni");
    Check((await Type("wotoru")).Live == "単位を取る", "Noun context");
    session.Reset();
    await Type("tanni");
    Check((await Type("setsumeisuru")).Live == "単に説明する", "Adverb context");
    Check((await Type("  ")).Live == "単位説明する" && !session.HasLiveCorrections, "Reverse alternate");
    session.Reset();
    Check((await Type("tan'i")).Live == "単位", "Explicit reading");
    session.Reset();
    Check((await Type("kantannisetsumeisuru")).Live == "簡単に説明する", "Respect word boundaries");
    session.Reset();
    Check((await Type("tanninn")).Live == "担任", "Respect a longer reading");
    session.Reset();
    Console.WriteLine("PASS: TANNI noun, adverb, manual selection and word boundaries");
    var a = await Type("hashi");
    Check(a.Live == "橋" && !a.Choosing, a.Live);
    var chosen = await Type(" ");
    Check(chosen.Live == "箸", chosen.Live);
    Check((await Type("wo")).Live.StartsWith("箸"), "manual choice not retained");
    Check((await Type("\x1b")).Live == "", "Esc");
    var full = await Type("hashiwotsukattesobawotabeta");
    Console.WriteLine("Live: " + a.Live + " → " + full.Live);
    Check(full.Live.Contains("箸"), full.Live);
    session.Reset();
    foreach (var (raw, expected) in new[] {
        ("ko-dekkusu", "codex"),
        ("ko-dekkususugoi", "codexすごい"),
        ("ko-dekkusutoiukatakanagodesu", "コーデックスというカタカナ語です"),
        ("chuuseinoko-dekkusuwotoshokandeshirabeta", "中世のコーデックスを図書館で調べた")
    })
    {
        var live = await Type(raw);
        Check(live.Live == expected, $"{raw} → {live.Live}");
        Check((await Type(".\r")).Commit == expected + "。", $"commit: {expected}");
        Console.WriteLine($"{raw}. → {expected}。");
    }
    var spelling = await Type("ko-dekkususugoi ");
    Check(spelling.Options is ["こーでっくす", "コーデックス", "codex", ..] &&
        spelling.Options.Count(f => f == "コーデックス") == 1, "Registered katakana should have just one row");
    var keepKana = (char)(Composer.FirstCandidate + Array.IndexOf(spelling.Options, "コーデックス"));
    Check((await Type(keepKana + "ne.\r")).Commit == "コーデックスすごいね。", "manual name lost");

    var speech = new CorrectionDictionary(local);
    var opened = new WordBook(local);
    Check(speech.TryAddEquivalent("マック", "Mac"), "voice correction");
    var two = await Type("makkudekaihatsushite,makkudepotetowotabeta.\r");
    Check(two.Commit == "Macで開発して、マックでポテトを食べた。", two.Commit);
    Check((await Type("biggumakkuwotabeta.\r")).Commit == "ビッグマックを食べた。", "name inside a compound");
    Check(speech.TryAddEquivalent("仕様書", "使用書"), "kanji-only correction");
    Check((await Type("shiyousho")).Options.Contains("使用書"), "kanji surface match");
    session.Reset();
    string phrase = "音声、入力\r\n" + new string('あ', 129);
    Check(speech.TryAddEquivalent("テスト", phrase), "long voice correction");
    Check(!(await Type("tesuto")).Options.Contains(phrase), "out-of-range IME candidate");
    session.Reset();
    try { opened.Save(opened.Read()); throw new Exception("overwrote a voice correction"); }
    catch (InvalidDataException) { }
    var grid = new WordBook(local);
    grid.Save(grid.Read().Select(e => e.Reading == "こーでっくす" ? new Entry(e.Reading, ["Codex", "コーデックス"]) : e)
        .Append(new("はむたいぷ", ["HamType"])));
    speech.Refresh();
    Check(speech.FindMatches("テスト").Single().Candidates.Contains(phrase), "lost long voice correction on grid save");
    Check(speech.FindMatches("コーデックスすごい。").Single().Candidates.SequenceEqual(["Codex", "コーデックス"]),
        "typed casing change missing in voice dictionary");
    Check((await Type("ko-dekkususugoi.\r")).Commit == "Codexすごい。", "live case change");
    Check(speech.TryRemoveGroup(speech.Groups.ToList().FindIndex(g => g.Contains("Codex"))), "voice removal");
    Check((await Type("ko-dekkususugoi.\r")).Commit == "コーデックスすごい。", "deleted name resurrected");
    Check((await Type("hamutaipu.\r")).Commit == "HamType。", "fixed spelling lost on voice edit");
    var voice = new WindowsCandidates();
    var spoken = (await voice.ReviewAsync(new("青井さんと連絡する。", [], []), speech.Index, true, default))[0];
    var options = await voice.ManualAsync(spoken.Reading, spoken.Candidates[0]);
    Check(spoken.Source == "青井" && options is ["あおい", "アオイ", "青井", ..] && options.Contains("葵") &&
        speech.TryLearn([new(spoken.Reading, spoken.Candidates[0], "葵")]), "dictation name correction");
    var shared = await Type("aoi");
    Check(shared.Options.Contains("青井") && shared.Options.Contains("葵"), "dictation choices missing before Space in running IME");
    session.Reset();
    WordBook.Save(local, WordBook.Examples);
    Console.WriteLine("PASS: shared corrections, context, manual choice, group deletion and stale grid");
    var rapid = await Type("kyouhaiitennkidesu.youchuuigowotourokusuru.");
    Check(rapid.Commit == "今日はいい天気です。" && rapid.Live == "要注意語を登録する。", $"Rapid sentences: {rapid}");
    Check((await Type("\r")).Commit == rapid.Live && !session.Active, "stale composition");
    Check((await Type("aoi")).Live == "青い", "Space must not be needed for the initial conversion");
    var alternative = await Type(" ");
    Console.WriteLine("あおい → " + string.Join(" / ", alternative.Options));
    Check(alternative.Choosing && alternative.Live == "葵" && alternative.Selected == 3 &&
        alternative.Options is ["あおい", "アオイ", "青い", "葵", ..] &&
        alternative.Options.Length == alternative.Options.Distinct().Count(),
        "Missing or duplicate dictionary choices for あおい");
    foreach (var expected in new[] { "青い", "アオイ", "あおい", alternative.Options[^1] })
        Focus(await Type(Composer.Up.ToString()), expected, expected, 0);
    Focus(await Type(Composer.Down.ToString()), "あおい", "あおい", 0);
    for (int i = 0; i < alternative.Options.Length; i++)
        Check((await Type(" ")).Live == alternative.Options[(i + 1) % alternative.Options.Length], "Candidate cycle");
    Check((await Type("   desu")).Live == "葵です", "Manual phrase lost on continued input");
    Check((await Type("\r")).Commit == "葵です", "Manual phrase not committed");
    Check((await Type("aoi \b")).Live == "あお" && !session.HasLiveCorrections, "Reopen selected word without learning it");
    session.Reset();
    speech.Refresh();
    Check(speech.Entries.Single(g => g.Readings.Contains("あおい")).Forms.SequenceEqual(["青い", "葵"]) &&
        speech.FindMatches("葵です").Single().Candidates.SequenceEqual(["青い", "葵"]),
        "Only the original and final word should reach the other application");
    Check((await Type("aoi \u0003\r")).Commit == "aoi", "Original keys after switching candidates");
    var hana = await Type("aoihana\t");
    Check(hana.Live == "青い花" && hana.Options.Contains("鼻"), $"Select next clause without changing text: {hana.Live} / {string.Join(",", hana.Options)}");
    Check((await Type("\t ")).Live == "葵花", "Switch first clause without changing the next");
    session.Reset();
    var expanded = await Type("aoi ");
    Check(expanded.Options.Contains("青井") && expanded.Options.Contains("アオイ"),
        "Learning a name hid other dictionary or kana choices");
    session.Reset();
    var paper = await Type("kami ");
    Check(paper.Options.Contains("神") && paper.Options.Contains("紙") && paper.Options.Contains("髪"),
        "Other unregistered readings must have dictionary choices");
    session.Reset();
    Console.WriteLine("PASS: Windows dictionary alternatives, phrase boundaries, reverse cycle and manual spelling");
    static void Focus(Update state, string text, string target, int start)
    {
        Check(state.Choosing && state.Live == text && state.Commit == "" && state.TargetStart == start &&
            state.TargetLength == target.Length && state.Live.Substring(start, target.Length) == target &&
            state.Selected >= 0 && state.Options[state.Selected] == target,
            $"Expected {target} at {start} in {text}, got {state.Live} [{state.TargetStart},{state.TargetLength}]");
    }

    var users = await Type("ippannyu-za-");
    Check(users.Live == "一般ユーザー", $"ippannyu-za-: {users.Live}");
    Focus(await Type(Composer.Right.ToString()), "一般ユーザー", "一般", 0);
    Focus(await Type(Composer.Right.ToString()), "一般ユーザー", "ユーザー", 2);
    Check((await Type("toutenai\r")).Commit == "一般ユーザーと打てない", "Continue after ユーザー");
    Check((await Type("gamennya")).Live == "画面や", "gamennya");
    Check((await Type("settei\r")).Commit == "画面や設定", "Continue after や");
    Check((await Type("gamennyashashinnyadouga\r")).Commit == "画面や写真や動画", "Multiple nn + y boundaries");
    Check((await Type("hutannya\r")).Commit == "負担や", "hutannya");
    Check((await Type("ippannyu-za-nofutannyahiyou\r")).Commit == "一般ユーザーの負担や費用", "Both yu and ya");
    Check((await Type("futannimonarune\r")).Commit == "負担にもなるね", "Keep the ナ row");
    Check((await Type("gamennya\b")).Kana == "がめん", "Delete や in one step");
    session.Reset();
    Check((await Type("ippannyu-za-\b-\r")).Commit == "一般ユーザー", "Retype the last vowel");
    Check((await Type("ippannyu-za-" + Composer.Latin + "\r")).Commit == "ippannyu-za-", "Keep original keys");
    Check((await Type("ippannyu-su\r")).Commit == "一般ニュース", "Keep ニュース");
    Check((await Type("shinnyuu\r")).Commit == "侵入", "Keep んにゅう");
    Console.WriteLine("PASS: nn before y, clause selection, continuation and editing");

    var saved = File.ReadAllBytes(local);
    var direct = await Type("hannei");
    Check(direct.Kana == "はんねい" && direct.Live == "反映" && !direct.Choosing &&
        direct.Options is ["はんねい", "ハンネイ", "反映", "繁栄", ..], $"Direct HANNEI: {direct}");
    Focus(await Type(" "), "繁栄", "繁栄", 0);
    Check(!session.HasLiveCorrections && (await Type("wonegau\r")).Commit == "繁栄を願う", "Keep manual 繁栄");
    var wordMenu = await Type("hannei" + Composer.Right);
    Focus(wordMenu, "反映", "反映", 0);
    Check(wordMenu.Options.Contains("はんえい") && wordMenu.Options.Contains("半寧"), "Both readings must be available");
    Check((await Type("surutoutenaiyo\r")).Commit == "反映すると打てないよ", "Keep 反映 in context");
    Check((await Type("hanneisuruto\r")).Commit == "反映すると", "Automatic 反映");
    Check((await Type("setteiwohanneisuru.\r")).Commit == "設定を反映する。", "Automatic 反映 inside a sentence");
    Check((await Type("hanneiwonegau\r")).Commit == "繁栄を願う", "Automatic 繁栄 in context");
    Check((await Type("hanneinojidai\r")).Commit == "繁栄の時代", "Rank the alternate reading in context");
    Check((await Type("hanneishinai\r")).Commit == "反映しない", "Do not attach し to the noun");
    Check((await Type("hanneitokamo\r")).Commit == "反映とかも", "Do not attach と to the noun");
    Check((await Type("hanneika\r")).Commit == "半値以下" && (await Type("hanneijou\r")).Commit == "半値以上",
        "Keep the boundary after 半値");
    Check((await Type("hannei" + Composer.Hiragana + "\r")).Commit == "はんねい", "Keep original kana");
    Check((await Type("hannei" + Composer.Latin + "\r")).Commit == "hannei", "Keep original keys");
    Check((await Type("hannei\bi\r")).Commit == "反映", "Re-enter final vowel");
    Check((await Type("hannei \r")).Commit == "繁栄", "Queued Space for 繁栄");
    foreach (string raw in new[] { "han'nei", "hannnei", "hannou", "gohanneiro" })
    {
        var unchanged = await engine.ConvertAsync(Romaji.Parse(raw, true).Kana);
        Check((await Type(raw + "\r")).Commit == unchanged.Text, $"Changed the reading of {raw}");
    }
    Check((await Type("han'ei\r")).Commit == "反映", "Explicit syllable boundary");
    await engine.ConvertAsync("はんえい");
    Check(File.ReadAllBytes(local).SequenceEqual(saved), "A different reading is not a word correction");
    Console.WriteLine("PASS: HANNEI direct 反映, Space 繁栄, context, boundaries, editing and dictionary");

    var split = await Type("han'nei");
    Check(split.Kana == "はんねい" && split.Live.EndsWith("寧"), split.Live);
    Focus(await Type(Composer.Right.ToString()), split.Live, split.Live[..^1], 0);
    var joined = await Type(Composer.ExtendRight.ToString());
    Focus(joined, split.Live, split.Live, 0);
    Check(joined.Options is ["はんねい", "ハンネイ", ..] && joined.Options.Contains("反映") &&
        joined.Options.Contains("繁栄") && joined.Options.Contains("半寧"), "Missing combined readings");
    Focus(await Type(Composer.ExtendRight.ToString()), split.Live, split.Live, 0);
    Focus(await Type(Composer.ExtendLeft.ToString()), split.Live, split.Live[..^1], 0);
    Focus(await Type(Composer.Right.ToString()), split.Live, "寧", split.Live.Length - 1);
    Focus(await Type(Composer.ExtendLeft.ToString()), split.Live, split.Live, 0);
    Focus(await Type(" "), "反映", "反映", 0);
    Check(!session.HasLiveCorrections && (await Type("surutoutenaiyo\r")).Commit == "反映すると打てないよ",
        "Keep the joined spelling before a typed suffix");
    Focus(await Type("han'nei" + Composer.ExtendLeft + "  "), "繁栄", "繁栄", 0);
    Check((await Type("wonegau\r")).Commit == "繁栄を願う", "Commit joined candidate from last clause");
    Focus(await Type("han'nei" + Composer.Right + "  "), "半寧", "半", 0);
    Focus(await Type(Composer.ExtendRight + " "), "反映", "反映", 0);
    Check((await Type("\r")).Commit == "反映", "Join after selecting 半");
    var middle = await Type("setteiwohan'neisuru." + Composer.Right + Composer.Right + Composer.ExtendRight);
    Focus(middle, "設定をはん寧する。", "はん寧", 3);
    var reflect = (char)(Composer.FirstCandidate + Array.IndexOf(middle.Options, "反映"));
    Focus(await Type(reflect.ToString()), "設定を反映する。", "反映", 3);
    Check((await Type("\r")).Commit == "設定を反映する。", "Only replace the selected span");
    await engine.ConvertAsync("はんえい");
    Check(File.ReadAllBytes(local).SequenceEqual(saved), "A joined range is not a word correction");
    WordBook.Save(local, [new("はんねい", ["潘寧"])]);
    Check((await Type("hannei\r")).Commit == "潘寧", "A fixed spelling takes priority");
    WordBook.Save(local, [new("は", ["は", "ハ"])]);
    var prefixMenu = await Type("ha" + Composer.Right);
    var ha = (char)(Composer.FirstCandidate + Array.IndexOf(prefixMenu.Options, "ハ"));
    Check((await Type(ha + "nnei")).Live == "ハん寧", "Keep selected ハ and syllabic ん");
    Focus(await Type(Composer.ExtendRight.ToString()), "ハん寧", "ハん寧", 0);
    Focus(await Type(" "), "反映", "反映", 0);
    Check(!session.HasLiveCorrections && (await Type(" \r")).Commit == "繁栄", "Join across a learned fragment");
    WordBook.Save(local, WordBook.Examples);
    var campus = await Type("toukyoudaigaku" + Composer.ExtendRight);
    Focus(campus, "東京大学", "東京大学", 0);
    Check(campus.Options.Contains("とうきょうだいがく") && campus.Options.Contains("東京大學"), "Combined dictionary lookup");
    Focus(await Type(Composer.ExtendLeft.ToString()), "東京大学", "東京", 0);
    session.Reset();
    const string weather = "今日の天気は雨";
    Focus(await Type("kyounotenkihaame" + Composer.ExtendRight), weather, "今日の", 0);
    foreach (string part in new[] { "今日の天気", "今日の天気は", weather })
        Focus(await Type(Composer.ExtendRight.ToString()), weather, part, 0);
    foreach (string part in new[] { "今日の天気は", "今日の天気", "今日の", "今日" })
        Focus(await Type(Composer.ExtendLeft.ToString()), weather, part, 0);
    Focus(await Type(Composer.Right.ToString()), weather, "天気", 3);
    Focus(await Type(Composer.ExtendLeft.ToString()), weather, "の天気", 2);
    Focus(await Type(Composer.ExtendLeft.ToString()), weather, "今日の天気", 0);
    Focus(await Type(Composer.Right.ToString()), weather, "天気", 3);
    session.Reset();
    foreach (char arrow in new[] { Composer.ExtendRight, Composer.ExtendLeft })
    {
        Focus(await Type("hannei" + arrow), "反映", "反映", 0);
        Focus(await Type(" "), "繁栄", "繁栄", 0);
        Check((await Type("\x1b")).Live == "", "Single clause must remain cancellable");
        foreach (char script in new[] { Composer.Hiragana, Composer.Katakana })
        {
            string kana = script == Composer.Hiragana ? "とうきょうだいがく" : "トウキョウダイガク";
            var selectedKana = await Type("toukyoudaigaku" + script + arrow);
            Focus(selectedKana, kana, kana, 0);
            int school = Array.IndexOf(selectedKana.Options, "東京大学");
            Check(school >= 0, "Missing kanji after selecting kana");
            Focus(await Type(((char)(Composer.FirstCandidate + school)).ToString()), "東京大学", "東京大学", 0);
            Check(!session.HasLiveCorrections, "Joining kana must not train the dictionary");
            session.Reset();
        }
        await Type("toukyoudaigaku");
        Focus(await Type("\b" + arrow), "東京だいが", "東京だいが", 0);
        session.Reset();
        var separated = await Type("hashi,hashi");
        int start = arrow == Composer.ExtendRight ? 0 : separated.Live.IndexOf('、') + 1;
        string side = separated.Live.Split('、')[start == 0 ? 0 : 1];
        Focus(await Type(arrow.ToString()), separated.Live, side, start);
        Focus(await Type(arrow.ToString()), separated.Live, side, start);
        session.Reset();
        foreach (string raw in new[] { "123", "github", "github.com", "youchuuigo" })
        {
            await Type(raw);
            Check(!(await Type(arrow.ToString())).Choosing, $"Shift selected literal or fixed text: {raw}");
            session.Reset();
        }
    }
    Check((await Type("unnei" + Composer.ExtendRight)).Options.Contains("運営"), "Alternate reading for another word");
    session.Reset();
    Console.WriteLine("PASS: Shift+arrows join and shrink clauses without learning fragments");

    var beforeJoin = File.ReadAllBytes(local);
    foreach (var (raw, text, reading) in DigitCases.Sentences)
    {
        string digit = text[..1], rest = text[1..], katakana = Romaji.Katakana(reading);
        var menu = await Type(raw + Composer.Right);
        Focus(menu, text, digit, 0);
        Check(menu.Options.SequenceEqual([reading, katakana, digit]), $"Digit menu for {raw}");
        Focus(await Type(" "), reading + rest, reading, 0);
        Check(!session.HasLiveCorrections, $"Learned digit in {raw}");
        Focus(await Type(Composer.Up.ToString()), text, digit, 0);
        Focus(await Type(Composer.Up.ToString()), katakana + rest, katakana, 0);
        Focus(await Type(Composer.Up.ToString()), reading + rest, reading, 0);
        Check((await Type("\r")).Commit == reading + rest, $"Commit digit in {raw}");
    }
    Focus(await Type("kyouha3kai" + Composer.Right + Composer.Right), "今日は3回", "3", 3);
    Focus(await Type(" "), "今日はさん回", "さん", 3);
    Focus(await Type(Composer.Right.ToString()), "今日はさん回", "回", 5);
    Focus(await Type(Composer.Left.ToString()), "今日はさん回", "さん", 3);
    Focus(await Type(Composer.ExtendRight.ToString()), "今日はさん回", "さん回", 3);
    Focus(await Type(Composer.ExtendLeft.ToString()), "今日はさん回", "さん", 3);
    Check((await Type("desu\r")).Commit == "今日はさん回です", "Continued input lost digit choice");
    Focus(await Type("3kai" + Composer.Left + Composer.Left), "3回", "3", 0);
    Focus(await Type(Composer.ExtendRight.ToString()), "3回", "3回", 0);
    Focus(await Type(Composer.ExtendLeft.ToString()), "3回", "3", 0);
    Check((await Type("   \r")).Commit == "3回", "Returning to the original digit");
    foreach (char shift in new[] { Composer.ExtendRight, Composer.ExtendLeft })
    {
        Focus(await Type("3youchuuigo." + shift), "3要注意語。", "3", 0);
        Focus(await Type(" "), "さん要注意語。", "さん", 0);
        session.Reset();
        Focus(await Type("youchuuigo3" + Composer.Left + " ." + shift), "要注意語さん。", "さん", 4);
        Focus(await Type(Composer.Up.ToString()), "要注意語3。", "3", 4);
        session.Reset();
        Focus(await Type("kaku2" + Composer.ExtendRight + " ." + shift), "角煮。", "角煮", 0);
        Check((await Type("\r")).Commit == "角煮。", "Shift committed a joined digit before Enter");
    }
    await Type("kaku23");
    Focus(await Type("\b" + Composer.Left), "書く2", "2", 2);
    session.Reset();
    await Type("3kai");
    Check((await Type("\b\b" + Composer.Right)) is { Choosing: false, Options.Length: 0 } && session.PassVerticalArrows,
        "A digit left alone by Backspace kept its menu");
    session.Reset();
    await Type("3kai" + Composer.Right + " ");
    Focus(await Type("\b\b" + Composer.Right), "さん", "さん", 0);
    Focus(await Type(Composer.Up.ToString()), "3", "3", 0);
    session.Reset();
    var wide = await engine.ConvertAsync("３かい");
    Check(wide.Parts[0].Value == "３" && wide.Parts[0].Forms is ["さん", "サン", "３"],
        "Full-width digit lost its original spelling");
    foreach (string literal in new[] { "3", "3.", "(3)", "123", "2.5", "2026/1/3", "2026-1-3", "1,234", "AI3", "https://github.com/3", "youchuuigo" })
    {
        var unchanged = await Type(literal);
        Check(session.PassVerticalArrows, $"Literal captured arrows: {literal}");
        foreach (var arrow in new[] { Composer.Left, Composer.Right, Composer.Up, Composer.Down, Composer.ExtendLeft, Composer.ExtendRight })
        {
            var cursor = await Type(arrow.ToString());
            Check(!cursor.Choosing && cursor.Live == unchanged.Live, $"Selected a literal in {literal}");
        }
        session.Reset();
    }
    Check((await Type("3 ")) is { Live: "3", Choosing: false, Options.Length: 0 }, "Space changed a number without Japanese text");
    session.Reset();
    await engine.ConvertAsync("さん");
    Check(beforeJoin.SequenceEqual(File.ReadAllBytes(local)), "Digit script changes reached the dictionary");
    Console.WriteLine("PASS: isolated digits are editable at the start and within Japanese text without learning");

    foreach (var (raw, head, tail) in new[] { ("kakuni", "核", "に"), ("kaku2", "書く", "2") })
    {
        foreach (char arrow in new[] { Composer.ExtendRight, Composer.ExtendLeft })
        {
            var whole = await Type(raw + arrow);
            Focus(whole, head + tail, head + tail, 0);
            Check(whole.Options is ["かくに", "カクニ", _, "角煮", ..], $"Missing whole reading: {raw}");
            Focus(await Type(" "), "角煮", "角煮", 0);
            Check(!session.HasLiveCorrections && (await Type("\r")).Commit == "角煮", $"Commit {raw}");
        }
        var first = await Type(raw + Composer.Right);
        Focus(first, head + tail, head, 0);
        if (tail == "2")
        {
            Focus(await Type(Composer.Left.ToString()), head + tail, tail, head.Length);
            Focus(await Type(Composer.Right.ToString()), head + tail, head, 0);
        }
        else Focus(await Type(Composer.Left.ToString()), head + tail, head, 0);
        int corner = Array.IndexOf(first.Options, "角");
        Check(corner >= 0, $"Missing 角 for {raw}");
        Focus(await Type(((char)(Composer.FirstCandidate + corner)).ToString()), "角" + tail, "角", 0);
        Focus(await Type(Composer.ExtendRight.ToString()), "角" + tail, "角" + tail, 0);
        Focus(await Type(Composer.ExtendLeft.ToString()), "角" + tail, "角", 0);
        Focus(await Type(Composer.ExtendRight + " "), "角煮", "角煮", 0);
        Focus(await Type(Composer.ExtendLeft.ToString()), "角" + tail, "角", 0);
        Focus(await Type(Composer.ExtendRight + " "), "角煮", "角煮", 0);
        Check((await Type("wotaberu.\r")).Commit == "角煮を食べる。", $"Lost joined spelling after {raw}");
        Check((await Type(raw + Composer.ExtendRight + " " + Composer.Latin + "\r")).Commit == raw, $"Lost keys: {raw}");
    }
    Focus(await Type("kakunisuru" + Composer.Right + Composer.ExtendRight), "核にする", "核に", 0);
    Focus(await Type(" "), "角煮する", "角煮", 0);
    session.Reset();
    Check((await Type("kakunisuru\r")).Commit == "核にする", "Converted a normal particle");
    Check((await Type("kakuninn\r")).Commit == "確認", "Changed the prefix of a longer word");
    Check((await Type("butanokakuni\r")).Commit == "豚の角煮", "Lost automatic 角煮 in context");
    Focus(await Type("sorani" + Composer.Right + Composer.ExtendRight), "空に", "空に", 0);
    session.Reset();
    var leading = await Type("2kai" + Composer.ExtendRight);
    Focus(leading, leading.Live, leading.Live, 0);
    Check(leading.Options[0] == "にかい" && leading.Options.Contains("二階"), "Leading digit lookup");
    session.Reset();
    foreach (string suffix in new[] { "22", "2.5", "2/3", "2,345", "2,3", "2-3", "2gatsu3nichi", "2AI", "AI2" })
    {
        var number = await Type("kaku" + suffix);
        Focus(await Type(Composer.ExtendRight.ToString()), number.Live, "書く", 0);
        session.Reset();
    }
    await engine.ConvertAsync("かくに");
    Check(beforeJoin.SequenceEqual(File.ReadAllBytes(local)), "Learned a fragment of a joined phrase");
    WordBook.Save(local, [new("かく", ["核", "角"]), new("に", ["に", "2"])]);
    Focus(await Type("kakuni" + Composer.Right + " " + Composer.Right + "  "), "角2", "2", 1);
    Focus(await Type(Composer.ExtendLeft + " "), "角煮", "角煮", 0);
    Check(!session.HasLiveCorrections && (await Type("\r")).Commit == "角煮", "Learned a converted digit");
    var twoMenu = await Type("kaku2" + Composer.Left);
    Focus(twoMenu, "書く2", "2", 2);
    Check(twoMenu.Options is ["に", "ニ", "2"], "A learned に/2 pair displaced the digit menu");
    Focus(await Type(Composer.ExtendLeft + " "), "角煮", "角煮", 0);
    session.Reset();
    WordBook.Save(local, [new("かく", ["核"])]);
    Check(!(await Type("kakuni" + Composer.ExtendRight)).Choosing, "Extended across a fixed spelling");
    WordBook.Save(local, WordBook.Examples);
    session.Reset();
    Console.WriteLine("PASS: Shift includes particles and isolated digits; 角に and 角2 convert to 角煮");

    // Windows splits てん + ぶ. Corrections learned for those fragments
    // must not prevent selecting the whole noun or the following 才.
    Entry[] fragments = [new("てん", ["転", "天", "点", "てん"]), new("ぶ", ["部", "ぶ"]), new("さい", ["際", "才"])];
    foreach (var rows in new[] { Array.Empty<Entry>(), fragments })
    {
        WordBook.Save(local, rows);
        var whole = await Type("tenbu" + Composer.Right);
        Focus(whole, whole.Live, whole.Live, 0);
        Check(whole.Options is ["てんぶ", "テンブ", ..] && whole.Options.Contains("天賦") &&
            whole.Options.Contains("天部") && whole.Options.Contains("天武"), "Whole noun menu");
        await Type(((char)(Composer.FirstCandidate + Array.IndexOf(whole.Options, "天賦"))).ToString());
        Check(!session.HasLiveCorrections && (await Type("nosai\r")).Commit == "天賦の才",
            "Do not learn alternate readings as homophones");
        Check(WordBook.Read(local).Length == rows.Length, "Alternate reading changed the shared dictionary");
        foreach (string raw in new[] { "tenbunosai", "tennbunosai" })
        {
            var talent = await Type(raw);
            Check(talent.Kana == "てんぶのさい" && talent.Live == "天賦の才" && !talent.Choosing,
                $"{raw} ({rows.Length} entries): {talent.Kana} → {talent.Live}");
            Check((await Type("\r")).Commit == "天賦の才", "Commit the complete expression");
        }
        await Type("tenbu");
        var head = await Type("nosai ");
        Focus(head, "天賦の才", "天賦", 0);
        Check(head.Options is ["てんぶ", "テンブ", "天賦", ..] && head.Options.Contains("天武"),
            "Keep the typed reading and whole-word alternatives");
        var warrior = (char)(Composer.FirstCandidate + Array.IndexOf(head.Options, "天武"));
        Focus(await Type(warrior.ToString()), "天武の才", "天武", 0);
        Focus(await Type(((char)(Composer.FirstCandidate + head.Selected)).ToString()), "天賦の才", "天賦", 0);
        var tail = await Type(Composer.Right.ToString());
        Focus(tail, "天賦の才", "才", 3);
        Check(tail.Options.Contains("際"), "Missing alternative for さい");
        var alternateSai = (char)(Composer.FirstCandidate + Array.IndexOf(tail.Options, "際"));
        Focus(await Type(alternateSai.ToString()), "天賦の際", "際", 3);
        Check((await Type("wo")).Live == "天賦の際を", "Continuation lost the manual spelling");
        session.Reset();
        Check((await Type("tenbunosaiwomotsu.\r")).Commit == "天賦の才を持つ。", "Reanalysis lost the expression");
        Check((await Type("tenpunosai\r")).Commit == "天賦の才", "Standard reading");
        Check((await Type("karenihatenbunosaigaaru.\r")).Commit == "彼には天賦の才がある。", "Embedded expression");
        Check((await Type("tenbutennou\r")).Commit == "天武天皇", "Keep the name separate from the expression");
        Check((await Type("tenmutennou\r")).Commit == "天武天皇", "Emperor's name");
        Check((await Type("kaitenbunosai\r")).Commit.StartsWith("回転部"), "Split a longer word at てん");
        Check((await Type("tenbunosainou\r")).Commit.EndsWith("の才能"), "Split a longer word at さい");
        Check((await Type("fairutenpunosainiha\r")).Commit == "ファイル添付の際には", "Unrelated homophone");
        Check((await Type("jissainiha\r")).Commit == "実際には", "Partial match inside 実際");
    }
    WordBook.Save(local, [..fragments, new("てんぶのさい", ["天部の祭"])]);
    Check((await Type("tenbunosaiwo\r")).Commit == "天部の祭を", "Explicit reading must win");
    Console.WriteLine("PASS: 天賦の才 with and without learned fragments, word selection and continuation");

    const string dateKeys = "ashitakyouyorimosukininareru";
    const string dateText = "明日今日よりも好きになれる";
    Entry[] dayPair = [new("あしたきょう", ["明日協", "明日今日"])];
    foreach (var rows in new[] { Array.Empty<Entry>(), dayPair })
    {
        WordBook.Save(local, rows);
        var beforeDates = File.ReadAllBytes(local);
        var dateCommit = await Type(dateKeys + "\r");
        Check(dateCommit.Commit == dateText, $"Immediate Enter with {rows.Length} entries: {dateCommit.Commit}");
        foreach (string chunk in new[] { "ashitakyou", "yo", "ri", "mo", "su", "ki", "ni", "na", "re", "ru" })
        {
            var live = await Type(chunk);
            Check(live.Live.StartsWith("明日今日") && !live.Choosing && live.Commit == "", $"{live.Kana} → {live.Live}");
        }
        Focus(await Type(Composer.Right.ToString()), dateText, "明日", 0);
        Focus(await Type(Composer.Right.ToString()), dateText, "今日", 2);
        Focus(await Type(Composer.ExtendLeft.ToString()), dateText, "明日今日", 0);
        Check((await Type("\r")).Commit == dateText && File.ReadAllBytes(local).SequenceEqual(beforeDates),
            "Browsing adjacent days must not change the dictionary");
        Check((await Type("ashitakyounoyotei\r")).Commit == "明日今日の予定", "Keep two date nouns before の");
    }
    var today = await Type("ashitakyou" + Composer.Left);
    Focus(today, "明日今日", "今日", 2);
    int capital = Array.IndexOf(today.Options, "京");
    Check(capital >= 0 && (await Type((char)(Composer.FirstCandidate + capital) + "yorimo")).Live == "明日京よりも",
        "Preserve a manual choice while typing");
    session.Reset();
    WordBook.Save(local, [new("", ["明日今日", "明日・今日"])]);
    var days = await Type("ashitakyou" + Composer.Right);
    Focus(days, "明日今日", "明日", 0);
    var range = await Type(Composer.ExtendRight.ToString());
    Check(range.Options.Contains("明日・今日"), "A manual range should still offer the registered pair");
    session.Reset();
    WordBook.Save(local, [..dayPair, new("あした", ["あした"]), new("あしたきょうよりも", ["日程比較"])]);
    Check((await Type("ashitakyou\r")).Commit == "あした今日", "Keep an individual fixed spelling");
    Check((await Type("ashitakyouyorimo\r")).Commit == "日程比較", "Keep looking for a longer fixed spelling");
    WordBook.Save(local, [new("あしたきょう", ["明日協"])]);
    Check((await Type(dateKeys + "\r")).Commit == "明日協よりも好きになれる", "Keep a fixed spelling across days");
    WordBook.Save(local, []);
    foreach (var (raw, expected) in new[] {
        ("bokuha" + dateKeys, "僕は" + dateText), ("asattekyouyorimosukininareru", "明後日今日よりも好きになれる"),
        ("ashitakyoutoniiku", "明日京都に行く"), ("ashitakyouryokusuru", "明日協力する"),
        ("ashitakyouyosuru", "明日供与する"), ("ashitakyoushitsuniiku", "明日教室に行く"),
        ("ashitakyougisuru", "明日協議する"), ("shakaijinn", "社会人"), ("noukyou", "農協")
    })
        Check((await Type(raw + "\r")).Commit == expected, $"Unexpected segmentation: {raw}");
    Console.WriteLine("PASS: consecutive days stay separate during typing, selection and commit; preserve compounds and fixed names");
    const string longKeys = "shindomoderuwotsukattegazounoshindowosuiteishitekarajishinnoshindowohakaru";
    const string longText = "深度モデルを使って画像の深度を推定してから地震の震度を測る";
    var longCommit = await Type(longKeys + "\r");
    Check(longCommit.Commit == longText && !session.Active,
        $"Immediate Enter on a long reading: {longCommit.Commit}");
    Focus(await Type(longKeys + Composer.Left), longText, "測る", longText.Length - 2);
    Check((await Type("\r")).Commit == longText, "Immediate Left lost the sentence on commit");
    foreach (char c in longKeys + "!") session.Step(c);
    var immediate = session.Step(' ');
    Check(immediate.Live.EndsWith('❗') && immediate.TargetStart == immediate.Live.Length - 1 &&
        immediate.TargetLength == 1 && immediate.Commit == "", "Space did not immediately select just the mark");
    Focus(await Settle(immediate), longText + "❗", "❗", longText.Length);
    Focus(await Type(Composer.Left.ToString()), longText + "❗", "測る", longText.Length - 2);
    session.Reset();
    foreach (var (raw, expected) in new[] {
        ("shindomoderu", "深度モデル"),
        ("jishinnoshindowohakaru", "地震の震度を測る"),
        ("gakushuunoshindowokakuninsuru", "学習の進度を確認する"),
        ("shindomoderutojishinnoshindo", "深度モデルと地震の震度"),
        ("kaminimojiwokaku", "紙に文字を書く"),
        ("kaminiinoru", "神に祈る"),
        ("amewonamete,amegafuru", "飴をなめて、雨が降る"),
        ("amegayanda", "雨がやんだ"),
        ("hashiwotsukattesobawotabeta", "箸を使ってそばを食べた"),
        ("moderunoseidowoageru", "モデルの精度を上げる")
    })
    {
        var automatic = await Type(raw);
        Check(automatic.Live == expected && !automatic.Choosing, $"Empty dictionary: {raw} → {automatic.Live}");
        Check((await Type(".\r")).Commit == expected + "。", $"Commit after automatic choice: {raw}");
        Console.WriteLine($"  {raw} → {expected}");
    }
    Check(WordBook.Read(local).Length == 0, "Automatic choices modified the personal dictionary");
    Check((await Type("shindomoderu")).Live == "深度モデル", "Automatic model name");
    var depth = await Type(" ");
    Focus(depth, "深度モデル", "深度", 0);
    Check(depth.Options is ["しんど", "シンド", "深度", ..] && depth.Options.Contains("進度") && depth.Options.Contains("震度"),
        "Automatic selection lost Windows alternatives");
    var quake = (char)(Composer.FirstCandidate + Array.IndexOf(depth.Options, "震度"));
    Focus(await Type(quake.ToString()), "震度モデル", "震度", 0);
    Check((await Type("wotsukau.\r")).Commit == "震度モデルを使う。", "AI overrode a manual selection");
    Check((await Type("shindomoderu\r")).Commit == "深度モデル", "A learned alternative became a fixed replacement");
    speech.Refresh();
    Check(speech.Entries is [{ Readings: ["しんど"], Forms: ["深度", "震度"] }],
        "The original should be the AI spelling shown before the click, not the Windows default");
    string config = Path.Combine(temp.FullName, "settings.json");
    new ConversionSettings { UseContext = false }.Save(config);
    Check((await Type(dateKeys + "\r")).Commit == dateText, "Day boundaries must not depend on the scorer");
    var withoutAI = await Type("shindomoderu ");
    Focus(withoutAI, "震度モデル", "震度", 0);
    Check(withoutAI.Options.Contains("深度"), "Disabling automatic ranking lost the candidate list");
    session.Reset();
    new ConversionSettings { UseContext = true }.Save(config);
    WordBook.Save(local, []);
    var pair = new CorrectionDictionary(local);
    Check(pair.TryAddEquivalent("震度", "深度"), "Shared pair setup");
    Check((await Type("shindomoderu")).Live == "深度モデル", "Imported pair displaced automatic selection");
    var combined = await Type(" ");
    Focus(combined, "深度モデル", "深度", 0);
    Check(combined.Options is ["しんど", "シンド", "深度", "震度", ..] &&
        combined.Options.Contains("進度") && combined.Options.Distinct().Count() == combined.Options.Length,
        "The kana, AI choice and shared alternatives must all be on the first page");
    session.Reset();
    Check((await Type("gakushuunoshindowokakuninsuru.\r")).Commit == "学習の進度を確認する。",
        "A speech pair blocked a third Windows homophone");
    Check(WordBook.Read(local).Single().Forms.SequenceEqual(["震度", "深度"]), "Automatic ranking edited the speech pair");
    WordBook.Save(local, [new("しんどもでる", ["DepthNet"]), new("なんでやねん", ["なんでやねん！"])]);
    Check((await Type("shindomoderuwotsukau.\r")).Commit == "DepthNetを使う。", "Registered technical term lost");
    Check((await Type("sorehanandeyanenn\r")).Commit == "それはなんでやねん！", "Registered dialect phrase lost");
    WordBook.Save(local, WordBook.Examples);
    Console.WriteLine("PASS: live Windows homophones without registration, independent contexts, manual and personal overrides");

    const string keys = "aoisantorenrakushiyou";
    const string original = "青井さんと連絡しよう", corrected = "葵さんと連絡しよう";
    Focus(await Type(keys + Composer.Left), original, "しよう", 7);
    Focus(await Type(Composer.Left.ToString()), original, "連絡", 5);
    Check((await Type("\r")).Commit == original, "Arrow navigation changed the sentence");
    Focus(await Type(keys + Composer.Right), original, "青井", 0);
    Focus(await Type(Composer.Right.ToString()), original, "連絡", 5);
    session.Reset();
    foreach (var arrow in new[] { Composer.Left, Composer.Right })
    {
        Focus(await Type("aoi" + arrow), "青い", "青い", 0);
        Focus(await Type(arrow.ToString()), "青い", "青い", 0);
        Focus(await Type(" "), "葵", "葵", 0);
        Focus(await Type(arrow.ToString()), "葵", "葵", 0);
        await Type("\x1b");
    }
    foreach (var (arrow, expected) in new[] { (Composer.Up, "アオイ"), (Composer.Down, "葵") })
    {
        Focus(await Type("aoi" + arrow), expected, expected, 0);
        session.Reset();
        Focus(await Type(keys + arrow), original, "青井", 0);
        session.Reset();
        var fixedWord = await Type("youchuuigo" + arrow);
        Check(!fixedWord.Choosing && fixedWord.Live == "要注意語", "Arrow changed a fixed spelling");
        session.Reset();
    }
    Focus(await Type(keys + Composer.Down + Composer.Right + Composer.Up), "青井さんとレンラクしよう", "レンラク", 5);
    session.Reset();
    Check((await Type("youchuuigo ")).Live == "ようちゅういご" &&
        (await Type(Composer.Previous.ToString())).Live == "ヨウチュウイゴ", "Space script cycle without candidates");
    session.Reset();
    var bridge = await Type("hashi" + Composer.Right);
    Focus(bridge, "橋", "橋", 0);
    Check(bridge.Options is ["はし", "ハシ", "橋", "箸", "端", ..], "Kana must come before registered alternatives");
    Focus(await Type(Composer.Previous.ToString()), "ハシ", "ハシ", 0);
    Focus(await Type(Composer.Previous.ToString()), "はし", "はし", 0);
    Focus(await Type(((char)(Composer.FirstCandidate + 2)).ToString()), "橋", "橋", 0);
    Check((await Type("\r")).Commit == "橋", "Reverted kana choice");
    await engine.ConvertAsync("あおい");
    Check(!WordBook.Read(local).Any(e => e.Reading == "あおい") &&
        WordBook.Read(local).Single(e => e.Reading == "はし").Forms is ["橋", "箸", "端"],
        "Navigation, cancellation or reverting a kana choice modified the dictionary");
    // The original spelling can be deep in a personal list. Both shortcuts
    // and the expanded menu must still open at the same three visible rows.
    WordBook.Save(local, [new("はし", [..Enumerable.Range(1, 30).Select(i => "橋" + i), "ハシ", "橋"])]);
    var shortcuts = await Type("hashi");
    var many = await Type(Composer.Right.ToString());
    Focus(many, "橋", "橋", 0);
    Check(shortcuts.Options is ["はし", "ハシ", "橋", "橋1", ..] && shortcuts.Selected == 2 &&
        many.Options.Take(shortcuts.Options.Length).SequenceEqual(shortcuts.Options) &&
        many.Options.Count(f => f == "ハシ") == 1 && many.Options.Contains("橋30"),
        "Long personal list displaced the initial spelling or kana");
    Focus(await Type(Composer.FirstCandidate.ToString()), "はし", "はし", 0);
    await Type("\x1b");
    WordBook.Save(local, WordBook.Examples);
    Console.WriteLine("PASS: direct Left/Right select from either end without changing the first spelling");
    var initial = await Type(keys);
    Check(initial.Live == original && initial.TargetLength == 0 && initial.Options.Length == 0, "Premature target");
    var name = await Type(" ");
    Focus(name, original, "青井", 0);
    Check(name.Options.Contains("葵") && !name.Options.Contains("仕様"), "Wrong first candidates");
    Console.WriteLine("青井 → " + string.Join(" / ", name.Options));
    var verb = await Type("\u0006");
    Focus(verb, original, "しよう", 7);
    Check(verb.Options is ["しよう", "シヨウ", "仕様", "使用", ..] && verb.Selected == 0,
        "Already-hiragana word should remain selected on the first row");
    Console.WriteLine("しよう → " + string.Join(" / ", verb.Options));
    var contact = await Type("\u0006");
    Focus(contact, original, "連絡", 5);
    Console.WriteLine("連絡 → " + string.Join(" / ", contact.Options));
    Focus(await Type("\t\t "), corrected, "葵", 0);
    Focus(await Type("\t"), corrected, "連絡", 4);
    Focus(await Type("\t "), "葵さんと連絡シヨウ", "シヨウ", 6);
    Focus(await Type(" "), "葵さんと連絡仕様", "仕様", 6);
    Focus(await Type("\t"), "葵さんと連絡仕様", "葵", 0);
    Focus(await Type("\u0005\u0004\u0004"), corrected, "しよう", 6);
    Focus(await Type("\t"), corrected, "葵", 0);
    var committed = await Type("\r");
    Check(committed.Commit == corrected && committed.TargetLength == 0 && !committed.Choosing &&
        committed.Options.Length == 0 && !session.Active, "Confirm from first clause");
    var clicked = await Type(keys + " " + (char)(Composer.FirstCandidate + Array.IndexOf(name.Options, "葵")));
    Check(WordBook.Read(local).Single(e => e.Reading == "あおい").Forms is ["青井", "葵"] &&
        WordBook.Read(local).Single(e => e.Reading == "しよう").Forms is ["仕様", "使用"],
        "Revisiting a clause lost its original spelling or saved a reverted change");
    Focus(clicked, corrected, "葵", 0);
    Focus(await Type("\u0007\u0007  "), "葵さんと連絡仕様", "仕様", 6);
    Focus(await Type("\u0004\u0004\u0007"), corrected, "葵", 0);
    Check(!(await Type("\x1b")).Choosing && !session.Active, "Esc left the list open");
    var continued = await Type(keys + "  ne");
    Check(!continued.Choosing && continued.Live == corrected + "ね" && continued.TargetLength == 0, $"Continued input: {continued.Live}");
    session.Reset();
    Focus(await Type("aoisantoaoisann \t "), "青井さんと葵さん", "葵", 5);
    Focus(await Type("\u0005 "), "葵さんと葵さん", "葵", 0);
    Focus(await Type("\t\u0004"), "葵さんと青井さん", "青井", 4);
    Check((await Type("ne")).Live == "葵さんと青井さんね", "Lost the honorific between two corrections");
    session.Reset();
    Focus(await Type("hashitohashi "), "橋と橋", "橋", 0);
    Focus(await Type(" \t "), "箸と箸", "箸", 2);
    Check((await Type("\r")).Commit == "箸と箸", "Two registered words");
    Console.WriteLine("PASS: choose by position, wrap in either direction, preserve independent choices and continuation");
    await engine.ConvertAsync("はし");
    WordBook.Save(local, []);
    var verbMenu = await Type("shitemita" + Composer.Left);
    Focus(verbMenu, "してみた", "みた", 2);
    Check(verbMenu.Options.Contains("見た"), "Missing the inflected spelling 見た");
    var kanjiVerb = (char)(Composer.FirstCandidate + Array.IndexOf(verbMenu.Options, "見た"));
    var afterStop = await Type(kanjiVerb + "!");
    Check(afterStop.Commit == "" && afterStop.Live == "して見た！" && !afterStop.Choosing &&
        afterStop.TargetStart == 0 && afterStop.TargetLength == 0 && session.HasLiveCorrections,
        "Typing ! lost the manual spelling or left the candidate list open");
    Focus(await Type(Composer.Left.ToString()), "して見た！", "見た", 2);
    Focus(await Type(Composer.FirstCandidate.ToString()), "してみた！", "みた", 2);
    Check(!session.HasLiveCorrections && (await Type("\r")).Commit == "してみた！", "Reverted choice learned");

    foreach (var (key, suffix) in new[] { (".", "。"), ("?", "？"), (",", "、"), ("!?", "！？"), ("!", "！") })
    {
        var photo = await Type("shashinwomita" + key + Composer.Left);
        Focus(photo, "写真を見た" + suffix, "見た", 3);
        Check(photo.Options is ["みた", "ミタ", "見た", ..], "Menu must apply to the verb alone");
        Focus(await Type(new string(Composer.Up, 2)), "写真をみた" + suffix, "みた", 3);
        Check(session.HasLiveCorrections && WordBook.Read(local).Length == 0, "Learned before Enter");
        if (key == "!")
            Check((await Type("\r")).Commit == "写真をみた！" && !session.Active, "Enter lost the edited verb or mark");
        else
        {
            var cancelled = await Type("\x1b");
            Check(cancelled.Commit == "" && cancelled.Live == "" && !session.Active && !session.HasLiveCorrections,
                "Esc must discard the whole live sentence");
        }
    }
    await engine.ConvertAsync("みた");
    Check(WordBook.Read(local) is [{ Reading: "みた", Forms: ["見た", "みた"] }], "Learn only the confirmed verb");
    WordBook.Save(local, []);
    Console.WriteLine("PASS: select 見た after punctuation, restore みた, cancel or commit the whole sentence");
    var stale = new WordBook(local);
    await Type("aoi ");
    Check(WordBook.Read(local).Length == 0, "Saved an unconfirmed preview");
    await Type("\x1b");
    await Type("aoi \u0004\r");
    await Type("aoi \bdesu.\r");
    await Type("aoi \u0003\r");
    await Type("aoi ");
    session.Reset();
    using (var rejected = new Composer(engine, deferLearning: true))
    {
        Update result = default;
        foreach (char c in "aoi !") result = rejected.Step(c);
        result = await Settle(result, rejected);
        Check(result.Commit == "" && rejected.HasLiveCorrections && !rejected.HasCorrections,
            "Punctuation staged a host correction");
        Check((await Settle(rejected.Step('\r'), rejected)).Commit == "葵！" && rejected.HasCorrections,
            "No staged host correction");
    }
    await Type("! \r");
    var symbol = await Type("bikkuri ");
    await Type((char)(Composer.FirstCandidate + Array.IndexOf(symbol.Options, "❗")) + "\r");
    foreach (var (raw, plain, quote, black) in new[] {
        ("[]", "「」", "『』", "【】"), ("[", "「", "『", "【"), ("]", "」", "』", "】")
    })
    {
        var brackets = await Type(raw);
        Check(brackets.Live == plain && !brackets.Choosing && !session.PassVerticalArrows &&
            brackets.Options.Take(3).SequenceEqual([plain, quote, black]), $"Missing bracket choices for {raw}");
        Focus(await Type(" "), quote, quote, 0);
        Focus(await Type(Composer.Down.ToString()), black, black, 0);
        Focus(await Type(Composer.Previous.ToString()), quote, quote, 0);
        Check(!session.HasLiveCorrections && (await Type("\r")).Commit == quote, "Learned or lost bracket");
    }
    Focus(await Type("toukyou[]  "), "東京【】", "【】", 2);
    Check((await Type("\b")).Live == "東京【", "Deleting a closing bracket changed its opening");
    Check((await Type("AI]\r")).Commit == "東京【AI】", "Edited brackets did not match");
    Focus(await Type("[hashi] "), "『橋』", "』", 2);
    Check((await Type("desu\r")).Commit == "『橋』です", "Lost quotation around text");
    Check((await Type("[  AI[ AI]]\r")).Commit == "【AI『AI』】", "Nested quotes");
    Check((await Type("[] " + Composer.Latin + "\r")).Commit == "[]", "Lost original bracket keys");
    Check((await Type("https://example.com/[a]\r")).Commit == "https://example.com/[a]", "Brackets in URL");
    foreach (var (keysForName, form) in new[] {
        ("kakko", "【】"), ("kagikakko", "「」"), ("nijuukakko", "『』"), ("nijuukagikakko", "『』"),
        ("sumikakko", "【】"), ("sumitsukikakko", "【】")
    })
    {
        var menu = await Type(keysForName + " ");
        int index = Array.IndexOf(menu.Options, form);
        Check(index is >= 0 and < ConversionNavigation.CandidateRows, $"Missing {form} for {keysForName}");
        Check((await Type((char)(Composer.FirstCandidate + index) + "\r")).Commit == form, $"Pick {form}");
    }
    Check((await Type("kakkoii\r")).Commit == "かっこいい", "Bracket in ordinary prose");
    Console.WriteLine("PASS: bracket pairs, single keys, surrounding text, nested quotes, deletion and readings");

    Check((await Type("(4.")).Live == "（4。", "A final period remains Japanese punctuation");
    var fraction = session.Step('5');
    Check(fraction.Commit == "" && fraction.Live == "（4.5", "The next digit must reopen the point immediately");
    Check((await Type(")\r")).Commit == "（4.5）", "Decimal in parentheses");
    Focus(await Type("[4.5] "), "『4.5』", "』", 4);
    Focus(await Type(" "), "【4.5】", "】", 4);
    Check((await Type("\b\b")).Live == "【4。", "Deleting the fraction must reopen the period");
    Check((await Type("6]\r")).Commit == "【4.6】", "Lost bracket choice when editing a decimal");
    Focus(await Type("[4.5]5\b "), "『4.5』", "』", 4);
    Check((await Type("\r")).Commit == "『4.5』", "Corrected decimal missing from commit");
    Check((await Type("[4.5]  \u001b")).Commit == "" && !session.Active, "Esc left a committed decimal prefix");
    foreach (var (raw, expected) in new[] {
        ("4.5", "4.5"), ("(4.5)", "（4.5）"), ("4.", "4。"), ("4.5.", "4.5。"),
        ("toukyou(4.5).", "東京（4.5）。"),
        ("4.5\b\b6", "46"), ("4.5\b7", "4.7"), ("4..5", "4。。5"),
        ("[4.5]  " + Composer.Latin, "[4.5]"), ("(4.5)\b\b6)" + Composer.Latin, "(4.6)"),
        ("1,234", "1,234"), ("1,234,567.89", "1,234,567.89"), ("1,2,3", "1、2、3"),
        ("1,234\b", "1、23"), ("1,234\b5", "1,235"), ("1,234\b" + Composer.Latin, "1,23"),
        ("2026/12/27", "2026/12/27"), ("12/3\b4", "12/4"), ("12/AI", "12・AI"),
        ("https://example.com/4.5\b", "https://example.com/4.")
    })
        Check((await Type(raw + "\r")).Commit == expected, $"Numeric punctuation: {raw} → {expected}");
    var afterNumber = await Type("4.5.tsu");
    Check(afterNumber.Commit == "4.5。" && afterNumber.Live == "つ", "A sentence after a number must start separately");
    Check((await Type(".4.5")).Commit == "つ。" && (await Type("\r")).Commit == "4.5", "A digit after Japanese punctuation");
    Console.WriteLine("PASS: decimals, bracket edits, grouping, dates, punctuation and original numeric keys");
    await engine.ConvertAsync("あおい");
    Check(WordBook.Read(local).Length == 0, "Cancellation, deletion, failed host edit, override or symbol learned a word");
    WordBook.Save(local, [new("かっこ", ["括弧", "カッコ書き"])]);
    var personalBrackets = await Type("kakko ");
    Check(personalBrackets.Options.Contains("カッコ書き") && personalBrackets.Options.Contains("『』"),
        "Learned alternatives and bracket symbols must remain available together");
    session.Reset();
    WordBook.Save(local, []);
    var firstName = await Type(keys + " ");
    Focus(firstName, original, "青井", 0);
    var renamed = await Type("  \t\u0004\u0005\u0004");
    Focus(renamed, "葵さんとレンラクしよう", "葵", 0);
    var edited = await Type("ne.");
    Check(edited.Live == "葵さんとレンラクしようね。" && edited.Commit == "" && session.HasLiveCorrections &&
        WordBook.Read(local).Length == 0, "Lost or learned corrections on punctuation");
    Check((await Type("\r")).Commit == edited.Live, "Lost corrections on Enter");
    await engine.ConvertAsync("あおい");
    speech.Refresh();
    Check(speech.Entries is [{ Readings: ["あおい"], Forms: ["青井", "葵"] },
        { Readings: ["れんらく"], Forms: ["連絡", "レンラク"] }], "Learned unrelated words or intermediate choices");
    try { stale.Save(stale.Read()); throw new Exception("Stale grid erased learned words"); }
    catch (InvalidDataException) { }
    var both = await Type("hashitohashi ");
    var second = await Type((char)(Composer.FirstCandidate + Array.IndexOf(both.Options, "箸")) + "\t");
    Check((await Type((char)(Composer.FirstCandidate + Array.IndexOf(second.Options, "端")) + "\r")).Commit == "箸と端",
        "Two manual spellings of the same reading");
    var next = await engine.ConvertAsync("はし");
    Check(next.Parts.Single().Forms is ["橋", "箸", "端"] &&
        WordBook.Read(local).Single(e => e.Reading == "はし").Forms.SequenceEqual(next.Parts[0].Forms),
        "Same-reading corrections did not survive the next conversion and reload");
    WordBook.Save(local, WordBook.Examples);
    Console.WriteLine("PASS: learn only committed corrections, multiple clauses, same reading, host rejection and live sharing");
    var mark = await Type("!");
    Check(mark.Live == "！" && mark.Commit == "" && !mark.Choosing, "Exclamation committed before Space");
    var red = await Type(" ");
    Focus(red, "❗", "❗", 0);
    Check(red.Options.Contains("!") && red.Options.Contains("❕") && red.Options.Contains("⁉️"), "Missing exclamation forms");
    Focus(await Type("\u0004"), "！", "！", 0);
    Focus(await Type("\u0004"), "!", "!", 0);
    Check((await Type("\r")).Commit == "!" && !session.Active, "Half-width mark");
    var reaction = await Type("ko-dekkususugoi! ");
    Focus(reaction, "codexすごい❗", "❗", "codexすごい".Length);
    var nextSentence = await Type("tsu.");
    Check(nextSentence.Commit == reaction.Live && nextSentence.Live == "つ。", "Next input lost the selected mark");
    Check((await Type("\r")).Commit == "つ。", "Period after emoji");
    var repeated = await Type("!!tsu!?");
    Check(repeated.Commit == "！！" && repeated.Live == "つ！？", "Ordinary punctuation in continuous input");
    Check((await Type("\b")).Live == "つ！" && (await Type("\r")).Commit == "つ！", "Delete just the last mark");
    var variants = await Type("! ");
    var doubled = (char)(Composer.FirstCandidate + Array.IndexOf(variants.Options, "‼️"));
    Focus(await Type(doubled.ToString()), "‼️", "‼️", 0);
    Check((await Type("\b")).Live == "" && !session.Active, "Backspace left part of an emoji");
    Focus(await Type("hashitohashi! " + doubled), "橋と橋‼️", "‼️", 3);
    Focus(await Type(Composer.Left + " " + Composer.Left + " "), "箸と箸‼️", "箸", 0);
    var withoutMark = await Type("\b");
    Check(withoutMark.Live == "箸と箸" && withoutMark.Commit == "" && !withoutMark.Choosing,
        "Backspace must remove the complete emoji and preserve both word choices");
    Check((await Type("?" + Composer.Release)).Commit == "箸と箸？" && !session.Active, "Release lost edits");
    var comma = await Type("hashi, tsu");
    Check(comma.Commit == "" && comma.Kana == "はし、つ" && comma.Live.StartsWith("箸、", StringComparison.Ordinal),
        "Continuing after a comma split the sentence or lost the edited word");
    session.Reset();
    var cancelledTail = await Type("tsu?hashi!\x1b");
    Check(cancelledTail.Commit == "つ？" && cancelledTail.Live == "" && !session.Active,
        "Esc cancelled an earlier sentence or kept the current one");
    foreach (var reading in new[] { "bikkuri", "bikkurima-ku", "kantanfu" })
    {
        var words = await Type(reading + " ");
        Check(words.Options.Contains("❗") && words.Options.Contains("！"), $"No symbol candidates for {reading}");
        session.Reset();
    }
    Check((await Type("bikkurishita.\r")).Commit == "びっくりした。", "Automatic emoji in ordinary prose");
    Console.WriteLine("PASS: exclamation marks, emoji, readings, continuous typing and deletion");
    Check((await Type("sh\b")).Live == "s", "pending consonant");
    session.Reset();
    foreach (var (raw, before, after) in new[] {
        ("tsu","つ",""), ("tu","つ",""), ("ts","ts","t"), ("xtsu","っ",""),
        ("hashi","橋","は"), ("hashi ","箸","は"), ("toukyou","東京","とうきょ"),
        ("kya\u0001","きゃ","き"), ("ttsu\u0001","っつ","っ"), ("nn\u0001","ん",""),
        ("natsu\u0002","ナツ","ナ"), ("tsu\u0003","tsu","ts"),
        ("github","github","githu"), ("github.com","github.com","github.co")
    })
    {
        var first = await Type(raw);
        Check(first.Live == before, $"Before deletion: {raw}: {first.Live}");
        var result = await Type("\b");
        Check(result.Live == after && result.Commit == "" && session.Active == (after.Length > 0),
              $"Backspace: {before} → {result.Live}");
        if (session.Active) Check((await Type("\r")).Commit == after, $"Commit after deleting from {before}");
        session.Reset();
    }
    Check((await Type("tsu\bshi")).Live == "し", "stale consonant after rapid deletion");
    session.Reset();
    Check((await Type("kakitsu\u0001\b\u0003")).Live == "kaki", "F10 after deleting つ");
    session.Reset();
    Check((await Type("ttsu\u0001\ba\u0001")).Live == "っあ", "small っ became part of the next syllable");
    session.Reset();
    Check((await Type("github\bx")).Live == "githux", "reparsed a partially deleted English word");
    session.Reset();
    Check((await Type("github\b\b\b\b\b\b")).Live == "" && !session.Active, "repeated deletion");
    session.Reset();
    await Type("hashi ");
    await Type("wo");
    Check((await Type("\b")).Live == "箸", "lost earlier manual candidate");
    Check((await Type("wotsukattesobawotabeta")).Live == "箸を使ってそばを食べた", "continuation after deletion");
    session.Reset();
    Check((await Type("kyouhatennki")).Live == "今日は天気", "Weather phrase");
    var editing = await Type("\b");
    Check(editing.Live == "今日はてん" && editing.Commit == "" && !editing.Pending &&
          !session.HasLiveCorrections, $"Reopen final word: {editing.Live}");
    Check((await Type("s")).Live == "今日はてんs", "Partial replacement");
    Check((await Type("hi")).Live == "今日は天使", "Reconvert after editing");
    Check((await Type("\r")).Commit == "今日は天使", "Commit edited word");
    await Type("kyouhatennki");
    Check((await Type("\b\b")).Live == "今日はて", "Repeated deletion");
    session.Reset();
    await Type("tennki");
    Check((await Type("sh\b")).Live == "天気s" && (await Type("\b")).Live == "天気" &&
          (await Type("\bshi")).Live == "天使", "Pending letters before reopening the reading");
    session.Reset();
    await Type("hashi ");
    await Type("totennki");
    Check((await Type("\b")).Live == "箸とてん" && (await Type("shi")).Live == "箸と天使",
          "Earlier manual choice changed during correction");
    session.Reset();
    Console.WriteLine("PASS: Backspace edits the last reading while preserving earlier conversion");
    Check((await Type("nihon\x01\r")).Commit == "にほん","trailing n");
    Check((await Type("nihon!\u0001\r")).Commit == "にほん！", "F6 after punctuation lost the mark or trailing n");
    Check((await Type("HamType\x03\r")).Commit == "HamType", "literal");
    foreach (var (key, expected) in new[] {
        ('A',"A"), ('I',"AI"), ('w',"AIw"), ('o',"AIを"), ('\b',"AI"), ('\b',"A"), ('I',"AI")
    })
    {
        var now = session.Step(key);
        Check(now.Kana == expected && now.Live == expected && now.Commit == "", $"Immediate: {key} → {now}");
        var settled = await Settle(now);
        Check(settled.Live == expected && settled.Commit == "", $"Settled: {key} → {settled}");
    }
    Check((await Type("\r")).Commit == "AI", "Commit after editing uppercase letters");
    Check((await Type("hashi AI\r")).Commit == "箸AI", "Uppercase suffix lost the selected spelling");
    foreach (var (raw, expected) in new[] {
        ("A","A"), ("AI","AI"), ("AIwo","AIを"), ("AI!","AI！"), ("API","API"), ("GPU","GPU"),
        ("ai","愛"), ("aishiteru","愛してる"), ("kyouhaAIwotsukau","今日はAIを使う"),
        ("github","github"), ("GitHub","GitHub"), ("github.com","github.com"),
        ("https://github.com/a-b/Test?a=1","https://github.com/a-b/Test?a=1"),
        ("https://example.com/!Test","https://example.com/!Test"),
        ("https://example.com/a,b!?x=1.2","https://example.com/a,b!?x=1.2"),
        ("githubde","githubで"), ("GitHubni","GitHubに"), ("gittohabu","GitHub")
    })
    {
        var live = await Type(raw);
        Console.WriteLine($"{raw} → {live.Live}");
        Check(live.Live == expected && live.Commit == "", $"literal: {raw}");
        Check((await Type("\r")).Commit == expected, $"confirm: {raw}");
    }
    var latin = await Type("github ");
    Check(latin.Live == "GitHub" && latin.Options is ["github", "GitHub"], "case choice");
    session.Reset();
    Check((await Type("github\b\bx\bub")).Live == "github", "editing English");
    session.Reset();
    Console.WriteLine("PASS: uppercase letters, Japanese romaji, literal terms and addresses");
    WordBook.Save(local, [new("はし", ["箸", "端"])]);
    var byReading = await engine.ConvertAsync("はしをつかってそばをたべた");
    Check(byReading.Ranked && byReading.Text == "箸を使ってそばを食べた", byReading.Text);
    Check((await engine.ConvertAsync("はし")).Text == "橋", "uncertain reading must retain the Windows spelling");
    WordBook.Save(local, [new("はむたいぷ", ["HamType"])]);
    Check((await Type("hamutaipu")).Live == "HamType", "dictionary reload");
    File.WriteAllText(local, "{");
    session.Reset();
    Check((await Type("hamutaipu")).Live == "HamType", "partial JSON");
    session.Reset();
    Check(!session.Step(Composer.Poll).Pending, "stale after reset");
    File.Delete(local);
    WordBook.Save(local, WordBook.Examples);

    List<double> step = [], score = [];
    for (int i = 0; i < 20; i++)
    {
        session.Reset();
        foreach (char key in "kawanouenohashiwowatari,misedehashiwotsukattesobawotabeta")
        {
            var start = Stopwatch.GetTimestamp();
            session.Step(key);
            step.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        var end = Stopwatch.GetTimestamp();
        var state = await Settle(session.Step(Composer.Poll));
        score.Add(Stopwatch.GetElapsedTime(end).TotalMilliseconds);
        Check(state.Live.Contains("箸"), "lost rapid update");
    }
    Console.WriteLine($"PASS: {step.Count} keys; local Step p95 {step.Order().ElementAt((int)(step.Count*.95)):F3} ms, " +
        $"settle median {score.Order().ElementAt(score.Count/2):F1} ms / max {score.Max():F1} ms");
}
finally { temp.Delete(true); }
