namespace HamType;

internal static class Brackets
{
    static readonly string[] Pairs = ["「」", "『』", "【】", "（）", "〈〉", "《》", "［］", "〔〕", "“”", "‘’", "｛｝", "[]", "()", "{}"];
    static readonly string[] Open = Array.ConvertAll(Pairs, p => p[..1]);
    static readonly string[] Close = Array.ConvertAll(Pairs, p => p[1..]);

    internal static string[] Named(string reading) => reading switch
    {
        "かっこ" => Pairs,
        "かぎかっこ" => ["「」", "『』"],
        "にじゅうかっこ" or "にじゅうかぎかっこ" => ["『』"],
        "すみかっこ" or "すみつきかっこ" or "くろかっこ" => ["【】"],
        "まるかっこ" => ["（）"],
        _ => []
    };

    internal static Part Literal(string kana, int pick = 0)
    {
        string[] forms = kana switch { "「" => Open, "」" => Close, _ => Pairs };
        return new(kana, forms, pick, forms.Length) { Kind = PartKind.Bracket, BeforeChoice = pick == 0 ? null : kana };
    }

    // Match only within the live composition. Never add a closing key on the user's behalf.
    internal static void Match(Part[] parts, int changed = -1)
    {
        Stack<int> openings = new();
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Kind != PartKind.Bracket) continue;
            if (parts[i].Kana == "「") openings.Push(i);
            if (parts[i].Kana != "」" || !openings.TryPop(out int open)) continue;
            if (parts[open].Pick == parts[i].Pick) continue;
            if (changed == i) parts[open] = Literal("「", parts[i].Pick);
            else parts[i] = Literal("」", parts[open].Pick);
        }
    }
}
