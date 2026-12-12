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
            if (Override == Latin) return Raw + Stop;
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

    readonly Queue<Sentence> sealedLines = new();
    Sentence current = new();
    public bool Active => current.Raw.Length > 0 || sealedLines.Count > 0;

    void Schedule(bool finish)
    {
        var s = current;
        s.Reading = Romaji.Parse(s.Raw, finish, converter.Latin);
        if (s.Job?.Kana == s.Reading.Kana) return;
        if (s.Job != null) s.Job.Cancelled = true;
        s.Job = s.Reading.Kana == s.Last.Kana && !s.Provisional
            ? null : converter.Schedule(s.Reading.Kana);
    }

    void Seal(string stop)
    {
        Schedule(true);
        current.Stop = stop;
        sealedLines.Enqueue(current);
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
        current.Collect();
        switch (key)
        {
            case Poll: break;
            case '\x1b':
                if (current.Job != null) current.Job.Cancelled = true;
                current = new();
                break;
            case '\b':
                if (current.Raw.Length == 0) break;
                current.Raw = current.Raw[..^1];
                current.Override = '\0';
                Schedule(false);
                foreach (var span in current.Manual.Keys.ToArray())
                    if (span.Start + span.Kana.Length > current.Reading.Kana.Length)
                        current.Manual.Remove(span);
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
        while (sealedLines.TryPeek(out var line))
        {
            line.Collect((int)Math.Clamp(deadline - Environment.TickCount64, 0L, 100L));
            if (line.Job != null && key != '\r' && sealedLines.Count < 4) break;
            if (line.Job != null) line.Job.Cancelled = true;
            committed.Append(line.Render());
            sealedLines.Dequeue();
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
