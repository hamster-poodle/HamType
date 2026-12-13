using HamType;
using System.Diagnostics;
using System.Text;

Console.OutputEncoding = Encoding.UTF8;
static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}
foreach (var (raw, kana) in new[] {
    ("konnichiha","こんにちは"), ("shuppatsu","しゅっぱつ"), ("hinnyuu","ひんにゅう"),
    ("shin'you","しんよう"), ("keikenn","けいけん"), ("kon'ya","こんや"),
    ("kanji","かんじ"), ("maccha","まっちゃ"), ("dhi-suku","でぃーすく"),
    ("happyou","はっぴょう"), ("ryokou","りょこう"), ("gakkou","がっこう")
}) Check(Romaji.Parse(raw,true).Kana == kana, raw);

var temp = Directory.CreateTempSubdirectory("HamType-test-");
try
{
    string local = Path.Combine(temp.FullName,"test.json");
    using var engine = new Converter(new WordBook(local), Path.GetFullPath(args[0]));
    Check(await engine.Ready, $"Missing Windows IME ({engine.HasJapanese}) or model ({engine.HasModel})");
    using var session = new Composer(engine);

    async Task<Update> Settle(Update state)
    {
        long deadline = Environment.TickCount64 + 4000;
        string output = state.Commit;
        while (state.Pending && Environment.TickCount64 < deadline)
        {
            await Task.Delay(2);
            state = session.Step(Composer.Poll);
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
        Check((await Type(".")).Commit == expected + "。", "Punctuation");
    }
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
    var rapid = await Type("kyouhaiitennkidesu.youchuuigowotourokusuru.");
    Check(rapid.Commit == "今日はいい天気です。要注意語を登録する。", rapid.Commit);
    Check(!session.Active, "stale composition");
    Check((await Type("aoi")).Live == "青い", "Space must not be needed for the initial conversion");
    var alternative = await Type(" ");
    Console.WriteLine("あおい → " + string.Join(" / ", alternative.Options));
    Check(alternative.Choosing && alternative.Live == "葵" && alternative.Options[alternative.Selected] == "葵" &&
        alternative.Options.Contains("青い") && alternative.Options.Contains("あおい") &&
        alternative.Options.Contains("アオイ") && alternative.Options.Length == alternative.Options.Distinct().Count(),
        "Missing or duplicate dictionary choices for あおい");
    Check((await Type("\u0006")).Live == "青い", "Single-word Left");
    Check((await Type("\u0006")).Live == alternative.Options[^1], "Left wraps to the last candidate");
    Check((await Type("\u0007")).Live == "青い", "Right wraps to the first candidate");
    for (int i = 0; i < alternative.Options.Length; i++)
        Check((await Type(" ")).Live == alternative.Options[(i + 1) % alternative.Options.Length], "Candidate cycle");
    Check((await Type(" desu")).Live == "葵です", "Manual phrase lost on continued input");
    Check((await Type("\r")).Commit == "葵です", "Manual phrase not committed");
    Check((await Type("aoi \b")).Live == "" && !session.Active, "Delete selected single kanji");
    Check((await Type("aoi \u0003\r")).Commit == "aoi", "Original keys after switching candidates");
    var hana = await Type("aoihana\t");
    Check(hana.Live == "青い花" && hana.Options.Contains("鼻"), "Select next clause without changing text");
    Check((await Type("\t ")).Live == "葵花", "Switch first clause without changing the next");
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
    const string keys = "aoisantorenrakushiyou";
    const string original = "青井さんと連絡しよう", corrected = "葵さんと連絡しよう";
    var initial = await Type(keys);
    Check(initial.Live == original && initial.TargetLength == 0 && initial.Options.Length == 0, "Premature target");
    var name = await Type(" ");
    Focus(name, original, "青井", 0);
    Check(name.Options.Contains("葵") && !name.Options.Contains("仕様"), "Wrong first candidates");
    Console.WriteLine("青井 → " + string.Join(" / ", name.Options));
    var verb = await Type("\u0006");
    Focus(verb, original, "しよう", 7);
    Console.WriteLine("しよう → " + string.Join(" / ", verb.Options));
    var contact = await Type("\u0006");
    Focus(contact, original, "連絡", 5);
    Console.WriteLine("連絡 → " + string.Join(" / ", contact.Options));
    Focus(await Type("\t\t "), corrected, "葵", 0);
    Focus(await Type("\t"), corrected, "連絡", 4);
    Focus(await Type("\t "), "葵さんと連絡仕様", "仕様", 6);
    Focus(await Type("\t"), "葵さんと連絡仕様", "葵", 0);
    Focus(await Type("\u0005\u0004"), corrected, "しよう", 6);
    Focus(await Type("\t"), corrected, "葵", 0);
    var committed = await Type("\r");
    Check(committed.Commit == corrected && committed.TargetLength == 0 && !committed.Choosing &&
        committed.Options.Length == 0 && !session.Active, "Confirm from first clause");
    var clicked = await Type(keys + " " + (char)(Composer.FirstCandidate + Array.IndexOf(name.Options, "葵")));
    Focus(clicked, corrected, "葵", 0);
    Focus(await Type("\u0007\u0007 "), "葵さんと連絡仕様", "仕様", 6);
    Focus(await Type("\u0004\u0007"), corrected, "葵", 0);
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
    Check((await Type("sh\b")).Live == "s", "pending consonant");
    session.Reset();
    foreach (var (raw, before, after) in new[] {
        ("tsu","つ",""), ("tu","つ",""), ("ts","ts","t"), ("xtsu","っ",""),
        ("hashi","橋",""), ("hashi ","箸",""), ("toukyou","東京","東"),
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
    Console.WriteLine("PASS: Backspace removes one displayed character including つ, 橋, 東京 and literal English");
    Check((await Type("nihon\x01\r")).Commit == "にほん","trailing n");
    Check((await Type("HamType\x03\r")).Commit == "HamType", "literal");
    foreach (var (raw, expected) in new[] {
        ("github","github"), ("GitHub","GitHub"), ("github.com","github.com"),
        ("https://github.com/a-b/Test?a=1","https://github.com/a-b/Test?a=1"),
        ("githubde","githubで"), ("GitHubni","GitHubに"), ("gittohabu","GitHub")
    })
    {
        var live = await Type(raw);
        Console.WriteLine($"{raw} → {live.Live}");
        Check(live.Live == expected && live.Commit == "", $"literal: {raw}");
        Check((await Type("\r")).Commit == expected, $"confirm: {raw}");
    }
    Check((await Type("github ")).Live == "GitHub", "case choice");
    session.Reset();
    Check((await Type("github\b\bx\bub")).Live == "github", "editing English");
    session.Reset();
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
