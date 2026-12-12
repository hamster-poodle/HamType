using System.Text.Encodings.Web;
using System.Text.Json;

namespace HamType;

public sealed record Entry(string Reading, string[] Forms);

public sealed class WordBook
{
    public static string Local => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HamType", "words.json");
    public static string Shared => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KoeType", "dictionary.json");
    public static Entry[] Examples =>
    [
        new("ようちゅういご", ["要注意語"]),
        new("はし", ["橋", "箸", "端"]),
        new("しよう", ["仕様", "使用"])
    ];
    static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true
    };

    public static Entry[] Validate(IEnumerable<Entry> source)
    {
        List<Entry> result = [];
        HashSet<string> keys = [];
        foreach (var row in source)
        {
            if (row?.Reading == null || row.Forms == null) throw new InvalidDataException("単語の形式が正しくありません。");
            var reading = row.Reading.Trim();
            var forms = row.Forms.Select(t => t?.Trim() ?? "").Where(t => t.Length > 0).Distinct().ToArray();
            if (reading.Length is 0 or > 64 || !reading.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー'))
                throw new InvalidDataException($"{result.Count + 1} 行目の読みをひらがなで入力してください。");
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
        var bytes = JsonSerializer.SerializeToUtf8Bytes(Validate(rows), Json);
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

    public static string[][] FromKoeType(string path)
    {
        if (!File.Exists(path)) return [];
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        if (!document.RootElement.TryGetProperty("groups", out var groups)) return [];
        return groups.EnumerateArray()
            .Select(g => g.EnumerateArray().Select(t => t.GetString() ?? "").Distinct().ToArray())
            .Where(g => g.Length is >= 2 and <= 32 && g.All(t => t.Length is > 0 and <= 128 && !t.Any(char.IsControl)))
            .ToArray();
    }

    readonly string local, shared;
    DateTime localAt, sharedAt;
    bool initialized;
    Dictionary<string, string[]> byKana = [];
    Dictionary<string, string[]> byForm = [];
    int longestKey;
    public WordBook(string? local = null, string? shared = null) =>
        (this.local, this.shared) = (local ?? Local, shared ?? Shared);

    // Called by the converter thread. A bad edit must neither erase nor overwrite a good dictionary.
    internal void Refresh()
    {
        var l = File.GetLastWriteTimeUtc(local);
        var s = File.GetLastWriteTimeUtc(shared);
        if (initialized && localAt == l && sharedAt == s) return;
        if (!initialized || l != localAt)
        {
            try
            {
                byKana = Read(local).ToDictionary(e => e.Reading, e => e.Forms);
                localAt = l;
            }
            catch (Exception ex) when (IsDataError(ex)) { }
        }
        if (!initialized || s != sharedAt)
        {
            try
            {
                var map = new Dictionary<string, string[]>();
                foreach (var group in FromKoeType(shared))
                    foreach (string form in group) map[form] = group;
                byForm = map;
                sharedAt = s;
            }
            catch (Exception ex) when (IsDataError(ex)) { }
        }
        longestKey = Math.Max(byKana.Keys.Select(k => k.Length).DefaultIfEmpty().Max(),
                              byForm.Keys.Select(k => k.Length).DefaultIfEmpty().Max());
        initialized = true;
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
                if (kana.Length > longestKey && display.Length > longestKey) break;
                byForm.TryGetValue(display, out var sharedGroup);
                byKana.TryGetValue(kana, out var localGroup);
                if (localGroup is { Length: 1 })
                    best = new(kana, localGroup, 0);
                else if (localGroup != null && (localGroup.Contains(display) || sharedGroup == null))
                {
                    // Keep a plausible but unrelated Windows result (e.g. しよう as a verb).
                    bool registered = localGroup.Contains(display);
                    string[] forms = registered ? localGroup : [display, ..localGroup];
                    best = new(kana, forms, Array.IndexOf(forms, display), registered ? 0 : 1);
                }
                else if (sharedGroup != null)
                    best = new(kana, sharedGroup, Array.IndexOf(sharedGroup, display));
                else continue;
                end = j + 1;
            }
            parts.Add(best ?? new(words[i].Reading, [words[i].Value], 0));
            i = end;
        }
        return parts.ToArray();
    }
}
