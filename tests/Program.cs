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
    Check(a.Live == "橋", a.Live);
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
    Check(alternative.Live == "葵" && alternative.Options[alternative.Selected] == "葵" &&
        alternative.Options.Contains("青い") && alternative.Options.Contains("あおい") &&
        alternative.Options.Contains("アオイ") && alternative.Options.Length == alternative.Options.Distinct().Count(),
        "Missing or duplicate dictionary choices for あおい");
    Check((await Type("\u0004")).Live == "青い", "Reverse candidate");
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
