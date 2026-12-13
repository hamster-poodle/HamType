using System.Globalization;
using System.Text;

namespace HamType;

public readonly record struct Update(string Commit, string Live, bool Pending, string Kana, string[] Options, int Selected);

// Called serially by one input context. No keystroke waits for inference. Only an explicit
// commit/choice may briefly wait for a final reading (including a trailing single n).
public sealed class Composer(Converter converter) : IDisposable
{
    public const char Poll = '\0', Hiragana = '\x01', Katakana = '\x02', Latin = '\x03', Previous = '\x04';
    sealed class Sentence
    {
        public string Raw = "";
        // After deletion, the surviving reading is already formed. Only the
        // unfinished tail and new keys should enter the romaji parser again.
        public int Formed;
        string formedKeys = "";
        string Keys => Formed == 0 ? Raw : formedKeys + Raw[Formed..];
        public Reading Reading = new("", "");
        public Frame Last = new("", []);
        public bool Provisional;
        public Converter.Work? Job;
        public string Stop = "";
        public char Override;
        public int Selected;
        public Dictionary<(int Start, string Kana), string> Manual = [];

        public void Collect(int wait = 0)
        {
            if (Job != null && Job.Result.Task.Wait(wait))
            {
                Last = Job.Result.Task.Result;
                Provisional = false;
                Job = null;
            }
            else if (Job?.Preview is Frame ready) { Last = ready; Provisional = true; }
        }

        public string Render()
        {
            if (Override == Latin) return Keys + Stop;
            string kana = Reading.Kana;
            if (Override == Hiragana) return kana + Reading.Tail + Stop;
            if (Override == Katakana) return Romaji.Katakana(kana) + Reading.Tail + Stop;
            int start = 0;
            StringBuilder output = new();
            foreach (var part in Last.Parts)
            {
                if (!kana.AsSpan(start).StartsWith(part.Kana.AsSpan(), StringComparison.Ordinal)) break;
                output.Append(Manual.GetValueOrDefault((start, part.Kana), part.Value));
                start += part.Kana.Length;
            }
            return output.Append(kana.AsSpan(start)).Append(Reading.Tail).Append(Stop).ToString();
        }

        // Delete from the frame the user actually saw, even if a newer result
        // arrived between the last paint and this key. Keep earlier candidates live.
        public void Backspace(IReadOnlyList<string> latin)
        {
            if (Stop.Length != 0) { Stop = ""; return; }
            if (Job != null) Job.Cancelled = true;
            Job = null;
            Provisional = false;
            if (Override == Latin)
            {
                string keys = Keys;
                Raw = keys[..StringInfo.ParseCombiningCharacters(keys)[^1]];
                Formed = 0;
                formedKeys = "";
                Reading = Romaji.Parse(Raw, true, latin);
                Last = Frame.Literal(Reading.Kana);
                Manual.Clear();
                return;
            }

            string visible = Override == Katakana ? Reading.Kana : Render();
            string tail = Reading.Tail;
            int end = tail.Length == 0 ? StringInfo.ParseCombiningCharacters(visible)[^1] : visible.Length - tail.Length;
            if (tail.Length != 0) tail = tail[..^1];
            int start = 0, written = 0;
            List<Part> parts = [];
            if (Override == 0)
            {
                foreach (var p in Last.Parts)
                {
                    if (!Reading.Kana.AsSpan(start).StartsWith(p.Kana.AsSpan(), StringComparison.Ordinal)) break;
                    var value = Manual.GetValueOrDefault((start, p.Kana), p.Value);
                    if (written + value.Length > end) break;
                    parts.Add(p);
                    written += value.Length;
                    start += p.Kana.Length;
                }
            }
            foreach (var span in Manual.Keys.ToArray())
                if (span.Start >= start) Manual.Remove(span);
            string fragment = visible[written..end];
            if (fragment.Length > 0) parts.Add(new(fragment, [fragment], 0));
            string kana = Reading.Kana[..start] + fragment;
            formedKeys = Romaji.KeysForPrefix(Keys, kana, latin);
            Formed = kana.Length;
            Raw = kana + tail;
            Reading = new(kana, tail);
            Last = new(kana, parts.ToArray());
        }

        public (int Start, Part Part)[] Choices()
        {
            if (Last.Kana != Reading.Kana || Override != 0) return [];
            int offset = 0;
            List<(int, Part)> choices = [];
            foreach (var p in Last.Parts)
            {
                if (p.Forms.Length > 1) choices.Add((offset, p));
                offset += p.Kana.Length;
            }
            return choices.ToArray();
        }

        public int Selection(int start, Part p) =>
            Array.IndexOf(p.Forms, Manual.GetValueOrDefault((start, p.Kana), p.Value));
    }

    readonly List<Sentence> sealedLines = [];
    Sentence current = new();
    public bool Active => current.Raw.Length > 0 || sealedLines.Count > 0;

    void Schedule(bool finish)
    {
        var s = current;
        s.Reading = Romaji.Parse(s.Raw, finish, converter.Latin, s.Formed);
        if (s.Job?.Kana == s.Reading.Kana) return;
        if (s.Job != null) s.Job.Cancelled = true;
        s.Job = s.Reading.Kana == s.Last.Kana && !s.Provisional
            ? null : converter.Schedule(s.Reading.Kana);
    }

    void Seal(string stop)
    {
        Schedule(true);
        current.Stop = stop;
        sealedLines.Add(current);
        current = new();
    }

    public void Reset()
    {
        if (current.Job != null) current.Job.Cancelled = true;
        foreach (var item in sealedLines)
            if (item.Job != null) item.Job.Cancelled = true;
        sealedLines.Clear();
        current = new();
    }

    public Update Step(char key)
    {
        if (key != '\b') current.Collect();
        switch (key)
        {
            case Poll: break;
            case '\x1b':
                if (current.Job != null) current.Job.Cancelled = true;
                current = new();
                break;
            case '\b':
                if (current.Raw.Length == 0)
                {
                    if (sealedLines.Count == 0) break;
                    // A just-typed punctuation mark may still be waiting for scoring.
                    current = sealedLines[^1];
                    sealedLines.RemoveAt(sealedLines.Count - 1);
                }
                current.Backspace(converter.Latin);
                break;
            case '\r':
                if (current.Raw.Length > 0) Seal("");
                break;
            case '.': case '!': case '?':
                if (Romaji.IsAddress(current.Raw + key, converter.Latin)) goto default;
                Seal(key switch { '.' => "。", '!' => "！", _ => "？" });
                break;
            case Hiragana: case Katakana: case Latin:
                Schedule(true);
                current.Override = key;
                break;
            case ' ': case Previous: case '\t':
                Schedule(true);
                current.Collect(75);
                var picks = current.Choices();
                if (picks.Length == 0)
                {
                    if (key != '\t')
                        current.Override = current.Override switch { Hiragana => Katakana, Katakana => '\0', _ => Hiragana };
                }
                else if (key == '\t') current.Selected = (current.Selected + 1) % picks.Length;
                else
                {
                    var (start, part) = picks[current.Selected % picks.Length];
                    int n = part.Forms.Length;
                    int next = (current.Selection(start, part) + (key == Previous ? -1 : 1) + n) % n;
                    current.Manual[(start, part.Kana)] = part.Forms[next];
                }
                break;
            default:
                if (key < ' ' || key > '~') throw new ArgumentOutOfRangeException(nameof(key));
                if (current.Reading.Kana.Length >= 72) Seal("");
                current.Raw += key;
                current.Override = '\0';
                Schedule(false);
                break;
        }

        StringBuilder committed = new(), live = new();
        // A punctuation key creates a boundary, not a pause. Type the next sentence while the
        // previous one is still being scored; commit only a contiguous prefix, in input order.
        long deadline = Environment.TickCount64 + (key == '\r' ? 100 : 0);
        while (sealedLines.Count != 0)
        {
            var line = sealedLines[0];
            line.Collect((int)Math.Clamp(deadline - Environment.TickCount64, 0L, 100L));
            if (line.Job != null && key != '\r' && sealedLines.Count < 4) break;
            if (line.Job != null) line.Job.Cancelled = true;
            committed.Append(line.Render());
            sealedLines.RemoveAt(0);
        }
        foreach (var line in sealedLines) live.Append(line.Render());
        live.Append(current.Render());
        var choices = current.Choices();
        var selected = choices.Length > 0 ? choices[current.Selected % choices.Length] : default;
        return new(committed.ToString(), live.ToString(), current.Job != null || sealedLines.Count > 0,
            current.Reading.Kana + current.Reading.Tail, selected.Part?.Forms ?? [],
            selected.Part == null ? -1 : current.Selection(selected.Start, selected.Part));
    }

    public void Dispose() => Reset();
}
