using System.Text.Encodings.Web;
using System.Text.Json;

namespace HamType;

public sealed record Entry(string Reading, string[] Forms);

public sealed class WordBook
{
    public static string Local => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HamType", "words.json");
    public static Entry[] Examples =>
    [
        new("ようちゅういご", ["要注意語"]),
        new("はし", ["橋", "箸", "端"]),
        new("しよう", ["仕様", "使用"]),
        new("github", ["github", "GitHub"]),
        new("ぎっとはぶ", ["GitHub"])
    ];
    static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true
    };

    public static Entry[] Validate(IEnumerable<Entry> source)
    {
        List<Entry> result = [];
        HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
        foreach (var row in source)
        {
            if (row?.Reading == null || row.Forms == null) throw new InvalidDataException("単語の形式が正しくありません。");
            var reading = row.Reading.Trim();
            var forms = row.Forms.Select(t => t?.Trim() ?? "").Where(t => t.Length > 0).Distinct().ToArray();
            if (reading.Length is 0 or > 64 || !(reading.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー') ||
                char.IsAsciiLetter(reading[0]) && reading.All(char.IsAsciiLetterOrDigit)))
                throw new InvalidDataException($"{result.Count + 1} 行目の読みは、ひらがなか半角英数字で入力してください。");
            if (forms.Length is < 1 or > 32 || forms.Any(t => t.Length > 128 || t.Any(char.IsControl)))
                throw new InvalidDataException($"「{reading}」の表記を1〜32個入力してください。");
            if (!keys.Add(reading)) throw new InvalidDataException($"「{reading}」の読みが重複しています。");
            result.Add(new(reading, forms));
        }
        return result.ToArray();
    }

    public static Entry[] Read(string path)
    {
        try { return Validate(JsonSerializer.Deserialize<Entry[]>(File.ReadAllBytes(path)) ?? throw new JsonException()); }
        catch (FileNotFoundException) { return Examples; }
        catch (DirectoryNotFoundException) { return Examples; }
    }

    public static void Save(string path, IEnumerable<Entry> rows)
    {
        WriteJson(path, Validate(rows));
    }

    internal static void WriteJson<T>(string path, T value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    readonly string local;
    internal string Preferences { get; }
    DateTime localAt;
    Dictionary<string, string[]> byKana = new(StringComparer.OrdinalIgnoreCase);
    volatile string[] latin = [];
    public IReadOnlyList<string> Latin => latin;
    int longestKey;

    public WordBook(string? local = null)
    {
        this.local = local ?? Local;
        Preferences = ConversionSettings.PathFor(this.local);
        Refresh();
    }

    // Called by the converter thread. A bad edit must neither erase nor overwrite a good dictionary.
    internal void Refresh()
    {
        try
        {
            var modified = File.GetLastWriteTimeUtc(local);
            if (localAt == modified) return;
            var entries = Read(local);
            byKana = entries.ToDictionary(e => e.Reading, e => e.Forms, StringComparer.OrdinalIgnoreCase);
            longestKey = byKana.Keys.Select(k => k.Length).DefaultIfEmpty().Max();
            latin = byKana.Keys.Where(k => char.IsAsciiLetter(k[0])).OrderByDescending(k => k.Length).ToArray();
            localAt = modified;
        }
        catch (Exception ex) when (IsDataError(ex)) { }
    }

    public static bool IsDataError(Exception ex) => ex is IOException or UnauthorizedAccessException
        or JsonException or InvalidOperationException or InvalidDataException;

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
                if (kana.Length > longestKey) break;
                if (!byKana.TryGetValue(kana, out var localGroup)) continue;
                if (localGroup.Length == 1)
                    best = new(kana, localGroup, 0);
                else
                {
                    // Keep a plausible but unrelated Windows result (e.g. しよう as a verb).
                    bool registered = localGroup.Contains(display);
                    string[] forms = registered ? localGroup : [display, ..localGroup];
                    // A literal English token keeps its casing. Space still offers the other spellings.
                    int start = char.IsAsciiLetter(kana[0]) ? forms.Length : registered ? 0 : 1;
                    best = new(kana, forms, Array.IndexOf(forms, display), start);
                }
                end = j + 1;
            }
            if (best == null)
            {
                var word = words[i];
                bool japanese = word.Reading.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー');
                best = new(word.Reading, [word.Value], 0)
                {
                    Kind = !japanese ? PartKind.Fixed : !word.StartsPhrase ? PartKind.Continuation :
                        word.IsNoun ? PartKind.Word : PartKind.Phrase
                };
            }
            parts.Add(best);
            i = end;
        }
        return parts.ToArray();
    }
}
