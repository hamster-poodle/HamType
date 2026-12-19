using System.Globalization;
using System.Text;
using Hamster.Spelling;

namespace HamType;

// The target is a UTF-16 range in Live, independent of the index in Options.
// With no selection, its start is the boundary between sealed and editable text.
public readonly record struct Update(string Commit, string Live, bool Pending, string Kana, string[] Options, int Selected,
    int TargetStart = 0, int TargetLength = 0, bool Choosing = false);

// Called serially by one input context. A choice or commit can wait briefly;
// Pending lets the host release its edit lock while the same job finishes.
public sealed class Composer(Converter converter, bool deferLearning = false) : IDisposable
{
    public const char Poll = '\0', Hiragana = '\x01', Katakana = '\x02', Latin = '\x03', Previous = '\x04';
    public const char PreviousClause = '\x05', Left = '\x06', Right = '\x07', NextClause = '\t';
    // Unlike Enter, releasing the editor must end the composition in this update.
    public const char Release = '\f';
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
        bool provisional;
        public Converter.Work? Job;
        public string Stop = "";
        public bool Entered;
        public char Override;
        int selected = -1, targetEnd;
        bool multiple;
        Part? target;
        readonly Queue<(char Key, string Kana)> requests = new();
        bool continuing;
        Task<IReadOnlyList<string>>? candidates;
        int firstStep;
        public bool Pending => Job != null || candidates != null;
        public bool Choosing => !continuing && (target != null || requests.Count != 0);
        public bool WaitingForChoice => requests.Count != 0 || candidates != null;
        public long ChoiceStarted { get; private set; }

        public static Sentence Exclamation()
        {
            var forms = WindowsCandidates.Exclamations;
            return new()
            {
                Raw = "!", Reading = new("!", ""),
                Last = new("!", [new("!", forms, 0, forms.Length)])
            };
        }

        public void Schedule(Converter converter)
        {
            if (!WaitingForChoice) Start(converter, Reading.Kana);
        }

        void Start(Converter converter, string kana)
        {
            if (Job?.Kana == kana) return;
            Job?.Cancel();
            Job = kana == Last.Kana && !provisional ? null : converter.Schedule(kana, Last);
        }

        bool CollectFrame(Converter converter, int wait)
        {
            if (Job == null) return true;
            if (Job.Result.Task.Wait(wait)) Last = Job.Result.Task.Result;
            else
            {
                if (Job.Preview is not Frame ready) return false;
                // Even a ranked preview can still lack whole-clause decisions.
                // Show it without displacing a ranked prefix or anchoring a choice.
                if (converter.HasModel || requests.Count == 0)
                {
                    if (!Last.Ranked || !ready.Kana.StartsWith(Last.Kana, StringComparison.Ordinal))
                    {
                        Last = ready;
                        provisional = true;
                    }
                    return false;
                }
                // During model startup Windows choices are already usable.
                Last = ready;
                Job.Cancel();
            }
            provisional = false;
            Job = null;
            return true;
        }

        public void Collect(Converter converter, int wait = 0, char request = Poll)
        {
            long deadline = Environment.TickCount64 + wait;
            if (request != Poll)
            {
                // A broker message can contain several buffered keys. Don't
                // spend a fresh wait budget for each key behind the same job.
                if (!WaitingForChoice) ChoiceStarted = Environment.TickCount64;
                else deadline = 0;
                requests.Enqueue((request, Reading.Kana));
                continuing = false;
            }

            int Remaining() => (int)Math.Max(0, deadline - Environment.TickCount64);
            while (CollectFrame(converter, Remaining()))
            {
                if (candidates != null)
                {
                    if (!candidates.Wait(Remaining())) return;
                    var forms = candidates.Result;
                    candidates = null;
                    target = target!.WithOptions(forms, target.Value);
                    if (firstStep != 0) Pick(firstStep);
                }
                if (!requests.TryDequeue(out var next)) return;
                if (next.Key != Poll) Choose(converter, next.Key);
                else
                {
                    // Finish earlier edits before converting a typed suffix.
                    target = null;
                    selected = -1;
                    if (requests.Count == 0) continuing = false;
                    Start(converter, requests.TryPeek(out var following) ? following.Kana : Reading.Kana);
                }
            }
        }

        public string Render(List<ManualCorrection>? corrections = null)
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
                if (part.BeforeChoice is { } before && part.ShouldLearn)
                    corrections?.Add(new(part.Kana, before, part.Value));
                start += part.Kana.Length;
            }
            return output.Append(kana.AsSpan(start)).Append(Reading.Tail).Append(Stop).ToString();
        }

        // Edit the reading of the last word in the painted frame, even when a
        // newer analysis has finished in the meantime. Do not commit the prefix.
        public void Backspace(IReadOnlyList<string> latin)
        {
            if (Stop.Length != 0) { Stop = ""; return; }
            LeaveChoices();
            Job?.Cancel();
            Job = null;
            provisional = false;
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

            string tail = Reading.Tail;
            string kana = Reading.Kana;
            if (tail.Length != 0) tail = tail[..^1];
            else if (kana.Length != 0) kana = kana[..StringInfo.ParseCombiningCharacters(kana)[^1]];
            int start = 0;
            List<Part> parts = [];
            if (Override == 0)
            {
                for (int i = 0; i < Last.Parts.Length;)
                {
                    var word = Last.Clause(i, out int end);
                    if (!kana.AsSpan(start).StartsWith(word.Kana, StringComparison.Ordinal)) break;
                    for (; i < end; i++) parts.Add(Last.Parts[i]);
                    start += word.Kana.Length;
                }
            }
            if (start < kana.Length)
            {
                // Retain earlier choices during reanalysis. An unchanged value
                // never creates a correction in the shared dictionary.
                for (int i = 0; i < parts.Count; i++)
                    if (parts[i].BeforeChoice == null) parts[i] = parts[i] with { BeforeChoice = parts[i].Value };
                string fragment = kana[start..];
                parts.Add(new(fragment, [fragment], 0));
            }
            formedKeys = Romaji.KeysForPrefix(Keys, kana, latin);
            Formed = kana.Length;
            Raw = kana + tail;
            Reading = new(kana, tail);
            Last = new(kana, parts.ToArray());
        }

        public void LeaveChoices(bool extend = false)
        {
            if (extend && WaitingForChoice)
            {
                // Echo new kana now, but keep a queued manual pick ahead of
                // the next analysis. One boundary covers the whole suffix.
                if (!continuing) requests.Enqueue((Poll, ""));
                continuing = true;
                return;
            }
            requests.Clear();
            continuing = false;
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
            if (continuing || Last.Kana != Reading.Kana || Override != 0) return default;
            if (target == null)
            {
                // Before selection, one-click buttons require an unambiguous target.
                if (Choosing) return default;
                var (first, many) = Targets();
                if (many || first < 0 || Last.Parts[first].Forms.Length < 2) return default;
                // The shortcut buttons address the same rows as the full menu.
                var word = Last.Parts[first];
                return (word.HasFullList ? word : word.WithOptions([], word.Value), 0, 0);
            }
            var choice = candidates == null ? target : null;
            for (int i = 0; i < selected; i++) prefix += Last.Parts[i].Value.Length;
            return (choice, prefix, target.Value.Length);
        }

        void Pick(int delta)
        {
            int count = target!.Forms.Length;
            int pick = (target.Pick + delta % count + count) % count;
            // Keep the displayed spelling from before the first choice, including
            // an AI decision. Reopening a clause must not promote a preview.
            target = target with { Pick = pick, BeforeChoice = target.BeforeChoice ?? target.Value };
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
                if (Override != 0) return;
                if (target != null && !multiple) { Pick(key == Left ? -1 : 1); return; }
                // Enter from the caret at the end: Left wraps to the last
                // selectable clause, Right opens the first without skipping it.
                if (key == Left) key = PreviousClause;
                else if (target != null) key = NextClause;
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
            target = Last.Clause(selected, out targetEnd);
            // A learned pair must not hide the rest of the Windows list, even
            // for names and inflected words. Full lists and literal keys need no lookup.
            if (target.HasFullList)
            {
                if (delta != 0) Pick(delta);
                return;
            }

            candidates = converter.Candidates(target.Kana);
            firstStep = delta;
        }
    }

    readonly List<Sentence> sealedLines = [];
    readonly List<ManualCorrection> committedChoices = [], liveChoices = [];
    Sentence current = new();
    public bool Active => current.Raw.Length > 0 || sealedLines.Count > 0;
    public bool Submitted => current.Raw.Length == 0 && sealedLines is [.., { Entered: true }];
    public bool HasCorrections => committedChoices.Count != 0;
    public bool HasLiveCorrections => liveChoices.Count != 0;

    // Editors can defer learning until their document accepts the commit.
    // When the host ends a composition in place, only the last painted frame
    // counts, never a later result that has not been displayed.
    public void Confirm(bool includeLive = false)
    {
        if (includeLive)
        {
            committedChoices.AddRange(liveChoices);
            liveChoices.Clear();
        }
        if (!HasCorrections) return;
        converter.Learn([..committedChoices]);
        committedChoices.Clear();
    }

    void Schedule(bool finish)
    {
        var s = current;
        s.Reading = Romaji.Parse(s.Raw, finish, converter.Latin, s.Formed);
        s.Schedule(converter);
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
        current.Job?.Cancel();
        foreach (var item in sealedLines)
            item.Job?.Cancel();
        sealedLines.Clear();
        committedChoices.Clear();
        liveChoices.Clear();
        current = new();
    }

    public Update Step(char key)
    {
        if (key != '\b') current.Collect(converter);
        switch (key)
        {
            case Poll: break;
            case '\x1b':
                current.Job?.Cancel();
                current = new();
                break;
            case '\b':
                if (current.Raw.Length == 0)
                {
                    if (sealedLines.Count == 0) break;
                    if (sealedLines[^1].Entered)
                    {
                        // Delete from the visible text, without reopening a
                        // sentence already accepted by Enter for conversion.
                        var last = sealedLines[^1];
                        last.Backspace(converter.Latin);
                        if (last.Raw.Length == 0) sealedLines.RemoveAt(sealedLines.Count - 1);
                        break;
                    }
                    // A just-typed punctuation mark may still be waiting for scoring.
                    current = sealedLines[^1];
                    sealedLines.RemoveAt(sealedLines.Count - 1);
                }
                current.Backspace(converter.Latin);
                break;
            case '\r': case Release:
                if (current.Raw.Length > 0) Seal("");
                foreach (var line in sealedLines) line.Entered = true;
                break;
            case '!':
                if (Romaji.IsAddress(current.Raw + key, converter.Latin)) goto default;
                // Finish the preceding sentence, but leave just the mark
                // selectable. Space must work even before scoring finishes.
                if (current.Raw.Length > 0) Seal("");
                current = Sentence.Exclamation();
                break;
            case '.': case '?':
                if (Romaji.IsAddress(current.Raw + key, converter.Latin)) goto default;
                Seal(key == '.' ? "。" : "？");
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
                if (current.Raw == "!" || current.Reading.Kana.Length >= 72) Seal("");
                current.LeaveChoices(extend: true);
                current.Raw += key;
                current.Override = '\0';
                Schedule(false);
                break;
        }

        StringBuilder committed = new(), live = new();
        // A punctuation key creates a boundary, not a pause. Type the next sentence while the
        // previous one is still being scored; commit only a contiguous prefix, in input order.
        // One synchronous budget, including a buffered first choice. If the
        // model is running, an expired budget yields Pending, not a commit of
        // a partial score. The next key or poll drains the same sealed prefix.
        int commitWait = key is not ('\r' or Release) ? 0 :
            converter.HasModel && sealedLines.Any(s => s.Job != null && s.Reading.Kana.Length >= 24) ? 215 : 125;
        long deadline = Environment.TickCount64 + commitWait;
        if (commitWait > 0)
            foreach (var line in sealedLines)
                if (line.WaitingForChoice) deadline = Math.Min(deadline, line.ChoiceStarted + commitWait);
        while (sealedLines.Count != 0)
        {
            var line = sealedLines[0];
            line.Collect(converter, (int)Math.Clamp(deadline - Environment.TickCount64, 0L, commitWait));
            if (line.Pending && key != Release &&
                (line.Entered ? line.Override == 0 && (converter.HasModel || line.WaitingForChoice)
                              : sealedLines.Count < 4)) break;
            line.Job?.Cancel();
            committed.Append(line.Render(committedChoices));
            sealedLines.RemoveAt(0);
        }
        liveChoices.Clear();
        foreach (var line in sealedLines) live.Append(line.Render(liveChoices));
        var (choice, start, length) = current.Choice(live.Length);
        if (length == 0) start = live.Length;
        live.Append(current.Render(liveChoices));
        if (!deferLearning) Confirm();
        return new(committed.ToString(), live.ToString(), current.Pending || sealedLines.Count > 0,
            current.Reading.Kana + current.Reading.Tail, choice?.Forms ?? [], choice?.Pick ?? -1, start, length,
            current.Choosing);
    }

    public void Dispose() => Reset();
}
