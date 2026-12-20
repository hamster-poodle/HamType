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

    internal Part[] Match(List<Morph> words)
    {
        List<Part> parts = [];
        for (int i = 0; i < words.Count;)
        {
            // Require both boundaries, so a partial spelling such as 橋 in the name 橋本 won't match.
            string kana = "", display = "";
            Part? best = null;
            int end = i + 1;
            for (int j = i; j < words.Count; j++)
            {
                kana += words[j].Reading;
                display += words[j].Value;
                if (kana.Length > index.LongestKey && display.Length > index.LongestKey) break;
                if (index.Candidates(kana, display) is not { } localGroup || !CorrectionDictionary.FitsIme(localGroup)) continue;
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
