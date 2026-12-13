using System.Globalization;
using System.Text;

namespace HamType;

// The target is a UTF-16 range in Live, independent of the index in Options.
public readonly record struct Update(string Commit, string Live, bool Pending, string Kana, string[] Options, int Selected,
    int TargetStart = 0, int TargetLength = 0, bool Choosing = false);

// Called serially by one input context. No keystroke waits for inference. Only an explicit
// commit/choice may briefly wait for a final reading (including a trailing single n).
public sealed class Composer(Converter converter) : IDisposable
{
    public const char Poll = '\0', Hiragana = '\x01', Katakana = '\x02', Latin = '\x03', Previous = '\x04';
    public const char PreviousClause = '\x05', Left = '\x06', Right = '\x07', NextClause = '\t';
    // The TSF adapter sends an absolute list index for a click, never a sequence of simulated keys.
    public const char FirstCandidate = '\u0100', LastCandidate = '\u013f';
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
        int selected = -1, targetEnd;
        bool multiple;
        Part? target;
        Queue<char>? requests;
        Task<string[]>? candidates;
        int firstStep;
        public bool Pending => Job != null || candidates != null;
        public bool Choosing => target != null || requests is { Count: > 0 };

        public void Collect(Converter converter, int wait = 0, char request = Poll)
        {
            if (request != Poll) (requests ??= new()).Enqueue(request);
            long deadline = Environment.TickCount64 + wait;
            if (Job != null && Job.Result.Task.Wait(wait))
            {
                Last = Job.Result.Task.Result;
                Provisional = false;
                Job = null;
            }
            else if (Job?.Preview is Frame ready) { Last = ready; Provisional = true; }

            // Keep Space and arrow presses in order if the analysis or a dictionary
            // lookup is late. A subsequent Poll finishes them within the same sentence.
            if (Last.Kana != Reading.Kana) return;
            while (true)
            {
                if (candidates != null)
                {
                    if (!candidates.Wait((int)Math.Max(0, deadline - Environment.TickCount64))) return;
                    var forms = candidates.Result;
                    candidates = null;
                    target = new(target!.Kana, forms, 0, forms.Length);
                    if (firstStep != 0) Pick(firstStep);
                }
                if (requests == null || !requests.TryDequeue(out char key)) return;
                Choose(converter, key);
            }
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
                output.Append(part.Value);
                start += part.Kana.Length;
            }
            return output.Append(kana.AsSpan(start)).Append(Reading.Tail).Append(Stop).ToString();
        }

        // Delete from the frame the user actually saw, even if a newer result
        // arrived between the last paint and this key. Keep earlier candidates live.
        public void Backspace(IReadOnlyList<string> latin)
        {
            if (Stop.Length != 0) { Stop = ""; return; }
            LeaveChoices();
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
                    if (written + p.Value.Length > end) break;
                    parts.Add(p);
                    written += p.Value.Length;
                    start += p.Kana.Length;
                }
            }
            string fragment = visible[written..end];
            if (fragment.Length > 0) parts.Add(new(fragment, [fragment], 0));
            string kana = Reading.Kana[..start] + fragment;
            formedKeys = Romaji.KeysForPrefix(Keys, kana, latin);
            Formed = kana.Length;
            Raw = kana + tail;
            Reading = new(kana, tail);
            Last = new(kana, parts.ToArray());
        }

        public void LeaveChoices()
        {
            requests = null;
            candidates = null;
            target = null;
            selected = -1;
        }

        (int First, bool Multiple) Targets()
        {
            var parts = Last.Parts;
            int first = Array.FindIndex(parts, p => p.Selectable);
            return (first, first >= 0 && Array.FindIndex(parts, first + 1, p => p.Selectable) >= 0);
        }

        public (Part? Choice, int Start, int Length) Choice(int prefix)
        {
            if (Last.Kana != Reading.Kana || Override != 0) return default;
            if (target == null)
            {
                // Before Space, one-click buttons require an unambiguous target.
                if (Choosing) return default;
                var (first, many) = Targets();
                if (many || first < 0 || Last.Parts[first].Forms.Length < 2) return default;
                return (Last.Parts[first], 0, 0);
            }
            var choice = candidates == null ? target : null;
            for (int i = 0; i < selected; i++) prefix += Last.Parts[i].Value.Length;
            return (choice, prefix, target.Value.Length);
        }

        void Pick(int delta)
        {
            int count = target!.Forms.Length;
            int pick = (target.Pick + delta % count + count) % count;
            target = target with { Pick = pick, Kind = PartKind.Manual };
            // Browsing alone never changes segmentation. Only replace the chosen
            // reading span, even if a background scorer still holds the old frame.
            Last = Last with { Parts = [.. Last.Parts.AsSpan(0, selected), target, .. Last.Parts.AsSpan(targetEnd)] };
            targetEnd = selected + 1;
        }

        void Choose(Converter converter, char key)
        {
            if (key is >= FirstCandidate and <= LastCandidate)
            {
                int index = key - FirstCandidate;
                if (target != null && index < target.Forms.Length) Pick(index - target.Pick);
                return;
            }
            if (key is Left or Right)
            {
                if (target == null) return;
                if (!multiple) { Pick(key == Left ? -1 : 1); return; }
                key = key == Left ? PreviousClause : NextClause;
            }
            int delta = key == Previous ? -1 : key == ' ' ? 1 : 0;
            if (target != null && delta != 0)
            {
                Pick(delta);
                return;
            }
            var parts = Last.Parts;
            if (selected < 0)
            {
                (selected, multiple) = Targets();
                if (selected < 0)
                {
                    if (delta != 0)
                        Override = Override switch { Hiragana => Katakana, Katakana => '\0', _ => Hiragana };
                    return;
                }
                // First Space in a sentence selects without changing any spelling.
                if (multiple) delta = 0;
            }
            if (key is NextClause or PreviousClause)
            {
                int direction = key == NextClause ? 1 : -1;
                do { selected = (selected + direction + parts.Length) % parts.Length; } while (!parts[selected].Selectable);
            }
            Override = '\0';
            if (Job != null) Job.Cancelled = true;
            Job = null;
            Provisional = false;
            target = parts[selected];
            targetEnd = selected + 1;
            if (target.Forms.Length > 1)
            {
                if (delta != 0) Pick(delta);
                return;
            }

            if (target.Kind == PartKind.Phrase)
            {
                while (targetEnd < parts.Length && parts[targetEnd].Kind == PartKind.Continuation) targetEnd++;
                var phrase = parts[selected..targetEnd];
                target = new(string.Concat(phrase.Select(p => p.Kana)), [string.Concat(phrase.Select(p => p.Value))], 0);
            }
            candidates = converter.Candidates(target.Kana, target.Value);
            firstStep = delta;
        }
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
            ? null : converter.Schedule(s.Reading.Kana, s.Last);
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
        if (key != '\b') current.Collect(converter);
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
                current.LeaveChoices();
                Schedule(true);
                current.Override = key;
                break;
            case ' ': case Previous: case NextClause: case PreviousClause: case Left: case Right:
            case >= FirstCandidate and <= LastCandidate:
                Schedule(true);
                current.Collect(converter, 120, key);
                break;
            default:
                if (key < ' ' || key > '~') throw new ArgumentOutOfRangeException(nameof(key));
                if (current.Reading.Kana.Length >= 72) Seal("");
                current.LeaveChoices();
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
            line.Collect(converter, (int)Math.Clamp(deadline - Environment.TickCount64, 0L, 100L));
            if (line.Pending && key != '\r' && sealedLines.Count < 4) break;
            if (line.Job != null) line.Job.Cancelled = true;
            committed.Append(line.Render());
            sealedLines.RemoveAt(0);
        }
        foreach (var line in sealedLines) live.Append(line.Render());
        var (choice, start, length) = current.Choice(live.Length);
        live.Append(current.Render());
        return new(committed.ToString(), live.ToString(), current.Pending || sealedLines.Count > 0,
            current.Reading.Kana + current.Reading.Tail, choice?.Forms ?? [], choice?.Pick ?? -1, start, length,
            current.Choosing);
    }

    public void Dispose() => Reset();
}
