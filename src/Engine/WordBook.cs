using Hamster.Spelling;

namespace HamType;

public sealed record Entry(string Reading, string[] Forms);

public sealed class WordBook
{
    public static string Local => CorrectionDictionary.Local;
    public static Entry[] Examples => Rows(CorrectionDictionary.Examples);

    static Entry[] Rows(IEnumerable<WordGroup> groups) => groups.SelectMany(g =>
        g.Readings.DefaultIfEmpty("").Select(key => new Entry(key, g.Forms))).ToArray();

    Entry[] Validate(IEnumerable<Entry> source)
    {
        List<Entry> result = [];
        HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
        foreach (var row in source)
        {
            if (row?.Reading == null || row.Forms == null) throw new InvalidDataException("単語の形式が正しくありません。");
            var reading = row.Reading.Trim();
            var forms = row.Forms.Select(t => t?.Trim() ?? "").Where(t => t.Length > 0).Distinct().ToArray();
            if (reading.Length == 0 && forms.Length < 2)
                throw new InvalidDataException($"{result.Count + 1} 行目の読みを入力してください。");
            if (reading.Length > 64 || !(reading.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー') ||
                char.IsAsciiLetter(reading[0]) && reading.All(char.IsAsciiLetterOrDigit)))
                throw new InvalidDataException($"{result.Count + 1} 行目の読みは、ひらがなか半角英数字で入力してください。");
            // A phrase saved from dictation can exceed the IME's candidate
            // limits. Preserve it verbatim when editing other rows.
            if (!CorrectionDictionary.FitsIme(forms) && !dictionary.Entries.Any(g =>
                g.Readings.DefaultIfEmpty("").Contains(reading) && g.Forms.SequenceEqual(forms)))
                throw new InvalidDataException($"{result.Count + 1} 行目の表記は各128文字以内、1〜32個で入力してください。");
            if (reading.Length > 0 && !keys.Add(reading)) throw new InvalidDataException($"「{reading}」の読みが重複しています。");
            result.Add(new(reading, forms));
        }
        return result.ToArray();
    }

    public static Entry[] Read(string path) => new WordBook(path).Read();
    public static void Save(string path, IEnumerable<Entry> rows) => new WordBook(path).Save(rows);

    public Entry[] Read() => dictionary.Available ? Rows(dictionary.Entries)
        : throw new InvalidDataException("要注意語ファイルを読み込めません。");

    public void Save(IEnumerable<Entry> rows) => dictionary.Replace(Validate(rows).Select(e =>
        new WordGroup(e.Forms, e.Reading.Length == 0 ? [] : [e.Reading])));

    readonly CorrectionDictionary dictionary;
    internal string Preferences { get; }
    volatile SpellingIndex index;
    public IReadOnlyList<string> Latin => index.LiteralKeys;

    public WordBook(string? local = null)
    {
        dictionary = new(local);
        Preferences = local == null || local == Local ? ConversionSettings.Local : ConversionSettings.PathFor(local);
        index = dictionary.Index;
    }

    // Called by the converter thread. A bad edit must neither erase nor overwrite a good dictionary.
    internal void Refresh()
    {
        dictionary.Refresh();
        index = dictionary.Index;
    }

    internal void Learn(ManualCorrection[] corrections)
    {
        if (dictionary.TryLearn(corrections)) index = dictionary.Index;
    }

    public static bool IsDataError(Exception ex) => CorrectionDictionary.IsDataError(ex);

    internal string[]? Candidates(string kana, string display) =>
        index.Candidates(kana, display) is { } forms && CorrectionDictionary.FitsIme(forms) ? forms : null;

    static void SeparateDays(List<Morph> words)
    {
        static bool Day(string value) => value is "一昨日" or "昨日" or "明日" or "明後日";
        for (int i = 0; i < words.Count; i++)
        {
            var word = words[i];
            // Windows can switch from 今日 to the nominal suffix 協 when より becomes よりも.
            if (word.IsNoun && word.Value.EndsWith('協') && Day(word.Value[..^1]) && word.Reading.Length > 3 &&
                word.Reading.EndsWith("きょう", StringComparison.Ordinal))
            {
                word = word with { Reading = word.Reading[..^3], Value = word.Value[..^1] };
                words.Insert(i + 1, new("きょう", "今日", Pos: 104));
            }
            if (i + 1 >= words.Count || !Day(word.Value)) continue;
            var next = words[i + 1];
            // Keep 今日 visible through the first よ of より. A following する or を restores 供与.
            if (i + 2 == words.Count && next is { Reading: "きょうよ", Value: "供与" })
                next = next with { Value = "今日よ" };
            else if (next is not { Reading: "きょう", Value: "今日" }) continue;
            words[i] = word with { InExpression = true };
            words[i + 1] = next with { InExpression = true };
        }
    }

    internal Part[] Match(List<Morph> words)
    {
        SeparateDays(words);
        List<Part> parts = [];
        for (int i = 0; i < words.Count;)
        {
            // Require both boundaries, so a partial spelling such as 橋 in the name 橋本 won't match.
            string kana = "", display = "";
            Part? best = null;
            int end = i + 1;
            bool spansDays = false;
            for (int j = i; j < words.Count; j++)
            {
                kana += words[j].Reading;
                display += words[j].Value;
                if (kana.Length > index.LongestKey && display.Length > index.LongestKey) break;
                if (j > i && words[j] is { InExpression: true, Reading: "きょう" or "きょうよ" }) spansDays = true;
                if (Candidates(kana, display) is not { } localGroup) continue;
                // A learned spelling (e.g. に → 2) must not turn typed numbers into words.
                if (localGroup.Length > 1 && !char.IsAsciiLetter(kana[0]) && kana.Any(char.IsDigit)) continue;
                // Learned alternatives must not rejoin the dates. Keep looking for longer fixed entries.
                if (spansDays && localGroup.Length > 1) continue;
                if (localGroup.Length == 1)
                    best = new(kana, localGroup, 0);
                else
                {
                    // Keep a plausible but unrelated Windows result (e.g. しよう as a verb).
                    bool registered = localGroup.Contains(display);
                    string[] forms = registered ? localGroup : [display, ..localGroup];
                    // A literal English token keeps its casing. Space still offers the other spellings.
                    int start = char.IsAsciiLetter(kana[0]) ? forms.Length : registered ? 0 : 1;
                    // A correction pair imported from speech supplements the
                    // word's readings; it isn't an exhaustive IME dictionary.
                    best = new(kana, forms, Array.IndexOf(forms, display), start)
                    {
                        Common = j == i && registered && words[i] is { Common: true, IsNoun: true, StartsPhrase: true }
                            && display.Length > 0 && display[0] is >= '一' and <= '鿿'
                    };
                }
                end = j + 1;
            }
            if (best == null && words[i].Reading is "「" or "」")
            {
                bool pair = words[i].Reading == "「" && end < words.Count && words[end].Reading == "」";
                best = Brackets.Literal(pair ? "「」" : words[i].Reading);
                if (pair) end++;
            }
            if (best == null)
            {
                var word = words[i];
                bool japanese = word.Reading.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー');
                best = new(word.Reading, [word.Value], 0)
                {
                    Common = word.Common && word.StartsPhrase && japanese,
                    Kind = !japanese ? PartKind.Fixed : !word.StartsPhrase ? PartKind.Continuation :
                        word.IsNoun ? PartKind.Word : PartKind.Phrase
                };
            }
            if (end == i + 1 && words[i].InExpression) best = best with { InExpression = true };
            parts.Add(best);
            i = end;
        }
        return parts.ToArray();
    }
}
