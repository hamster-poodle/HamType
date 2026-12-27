using System.Text;

namespace HamType;

public readonly record struct Reading(string Kana, string Tail);

public static class Romaji
{
    static readonly Dictionary<string, string> Table = Build();

    static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Row(string prefix, string kana, string vowels = "aiueo")
        {
            for (int i = 0; i < vowels.Length; i++)
                map[prefix + vowels[i]] = kana[i].ToString();
        }
        Row("", "あいうえお");
        Row("k", "かきくけこ"); Row("g", "がぎぐげご");
        Row("s", "さしすせそ"); Row("z", "ざじずぜぞ");
        Row("t", "たちつてと"); Row("d", "だぢづでど");
        Row("n", "なにぬねの"); Row("h", "はひふへほ");
        Row("b", "ばびぶべぼ"); Row("p", "ぱぴぷぺぽ");
        Row("m", "まみむめも"); Row("r", "らりるれろ");
        Row("y", "やゆよ", "auo"); Row("w", "わを", "ao");
        Row("c", "かしくせこ");
        foreach (string p in new[] { "x", "l" })
        {
            Row(p, "ぁぃぅぇぉ");
            Row(p + "y", "ゃゅょ", "auo");
            map[p + "tu"] = map[p + "tsu"] = "っ";
            map[p + "wa"] = "ゎ";
            map[p + "ka"] = "ヵ"; map[p + "ke"] = "ヶ";
        }
        void Small(string prefix, string head, string tail, string vowels = "aiueo")
        {
            for (int i = 0; i < vowels.Length; i++)
                map[prefix + vowels[i]] = head + tail[i];
        }
        foreach (char k in "kgsztdnhbpmr")
            Small(k + "y", map[k + "i"], "ゃぃゅぇょ");
        foreach (var (p, h) in new[] { ("sh","し"), ("j","じ"), ("jy","じ"), ("ch","ち"), ("cy","ち") })
            Small(p, h, "ゃぃゅぇょ");
        foreach (var (p, h) in new[] { ("f","ふ"), ("v","ゔ"), ("ts","つ"), ("kw","く"), ("gw","ぐ"),
                                     ("q","く"), ("tw","と"), ("dw","ど"), ("wh","う") })
            Small(p, h, "ぁぃぅぇぉ");
        foreach (var (p, h) in new[] { ("th","て"), ("dh","で"), ("fy","ふ"), ("vy","ゔ") })
            Small(p, h, "ゃぃゅぇょ");
        map["ji"] = "じ"; map["shi"] = "し"; map["chi"] = "ち";
        map["fu"] = "ふ"; map["vu"] = "ゔ"; map["tsu"] = "つ";
        map["wi"] = "うぃ"; map["we"] = "うぇ"; map["ye"] = "いぇ";
        map["-"] = "ー"; map[","] = "、"; map["["] = "「"; map["]"] = "」";
        map["/"] = "・"; map["~"] = "〜"; map["("] = "（"; map[")"] = "）";
        return map;
    }

    static readonly HashSet<string> Prefixes = Table.Keys
        .SelectMany(s => Enumerable.Range(1, s.Length - 1).Select(i => s[..i])).ToHashSet();

    public static bool IsAddress(string raw, IReadOnlyList<string> latin)
    {
        if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return true;
        int dot = raw.IndexOf('.');
        return dot > 0 && latin.Contains(raw[..dot], StringComparer.OrdinalIgnoreCase);
    }

    // F10 can recover the original keys up to the last complete syllable.
    // A cut inside a syllable (きゃ → き) has no corresponding key boundary.
    internal static string KeysForPrefix(string raw, string keep, IReadOnlyList<string> latin)
    {
        if (raw.StartsWith(keep, StringComparison.Ordinal)) return keep;
        List<(int Key, int Kana)> boundaries = [];
        var reading = Parse(raw, false, latin, 0, boundaries);
        int shared = reading.Kana.AsSpan().CommonPrefixLength(keep.AsSpan());
        for (int i = boundaries.Count - 1; i >= 0; i--)
        {
            var (key, kana) = boundaries[i];
            if (kana <= shared) return raw[..key] + keep[kana..];
        }
        return keep;
    }

    public static Reading Parse(string raw, bool finish = false, IReadOnlyList<string>? latin = null) =>
        Parse(raw, finish, latin ?? [], 0);

    static bool NumericSeparator(string raw, int i)
    {
        if (i == 0 || !char.IsAsciiDigit(raw[i - 1])) return false;
        if (raw[i] == '/') return i + 1 < raw.Length && char.IsAsciiDigit(raw[i + 1]);
        // Keep Japanese enumeration (1、2、3) unless a group has exactly three digits.
        int end = i + 1;
        while (end < raw.Length && char.IsAsciiDigit(raw[end])) end++;
        return end == i + 4;
    }

    // After nn, start a fresh や・ゆ・よ unless the second n belongs to a
    // contracted sound. n'ya and n'nya always specify the boundary explicitly.
    static bool ReuseSecondN(ReadOnlySpan<char> rest, StringBuilder kana)
    {
        if (rest.IsEmpty) return false;
        if (rest[0] != 'y') return "aiueo".Contains(rest[0]);
        if (rest is ['y', 'i' or 'e', ..]) return true;
        if (rest.StartsWith("yuu")) return true; // 入・乳
        // Keep ゆー while ユーザー is still being typed; ニュース needs the n.
        if (rest.StartsWith("yu-")) return rest[3..] is not ([] or ['z'] or ['z', 'a', ..]);
        return kana is [.., 'こ'] && rest.StartsWith("yaku") || // こんにゃく
               kana is ['は'] && rest.StartsWith("ya");         // 般若
    }

    internal static Reading Parse(string raw, bool finish, IReadOnlyList<string> latin, int formed,
                                  List<(int Key, int Kana)>? boundaries = null)
    {
        if (IsAddress(raw, latin)) return new(raw, "");
        StringBuilder kana = new();
        for (int i = 0; i < raw.Length;)
        {
            boundaries?.Add((i, kana.Length));
            // Reparse the raw keys when a term completes: ぎ… -> github. Continue with kana
            // directly after the term (e.g. githubde) without switching the keyboard layout.
            int literal = 0;
            foreach (var term in latin)
                if (raw.AsSpan(i).StartsWith(term, StringComparison.OrdinalIgnoreCase))
                {
                    literal = term.Length;
                    break;
                }
            if (literal != 0)
            {
                kana.Append(raw.AsSpan(i, literal));
                i += literal;
                continue;
            }
            // Keep lookahead case-sensitive too: nA ends in んA and kA cannot form か.
            if (i < formed || char.IsAsciiLetterUpper(raw[i]) || raw[i] is ',' or '/' && NumericSeparator(raw, i))
            {
                kana.Append(raw[i++]);
                continue;
            }
            char c = raw[i];
            char next = i + 1 < raw.Length ? raw[i + 1] : '\0';
            if (c == 'n')
            {
                if (next == '\0' && !finish) return new(kana.ToString(), "n");
                if (next == 'n')
                {
                    bool reuse = ReuseSecondN(raw.AsSpan(i + 2), kana);
                    kana.Append('ん');
                    i += reuse ? 1 : 2;
                    continue;
                }
                if (!"aiueoy".Contains(next))
                {
                    kana.Append('ん');
                    i += next == '\'' ? 2 : 1;
                    continue;
                }
            }
            if ((c == next && "bcdfghjklmpqrstvwxyz".Contains(c)) ||
                (c == 't' && raw.AsSpan(i).StartsWith("tch")))
            {
                kana.Append('っ');
                i++;
                continue;
            }
            int n = Math.Min(4, raw.Length - i);
            while (n > 0 && !Table.ContainsKey(raw.Substring(i,n))) n--;
            if (n != 0)
            {
                kana.Append(Table[raw.Substring(i,n)]);
                i += n;
            }
            else if (!finish && raw.Length - i < 4 && Prefixes.Contains(raw[i..]))
                return new(kana.ToString(), raw[i..]);
            else
                kana.Append(raw[i++]);
        }
        return new(kana.ToString(), "");
    }

    public static string Katakana(string text) =>
        string.Concat(text.Select(c => c is >= 'ぁ' and <= 'ゖ' ? (char)(c + 0x60) : c));
}
