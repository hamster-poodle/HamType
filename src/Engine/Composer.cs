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
    // Unlike Space and Shift+Space, arrows never cycle scripts without a target.
    public const char Up = '\x10', Down = '\x11';
    public const char ExtendLeft = '\x12', ExtendRight = '\x13';
    // Unlike Enter, releasing the editor must end the composition in this update.
    public const char Release = '\f';
    // The TSF adapter sends an absolute list index for a click, never a sequence of simulated keys.
    public const char FirstCandidate = '\u0100', LastCandidate = '\u013f';
    sealed class Sentence
    {
        public string Raw = "";
        // After deletion, keep formed kana intact but reparse an unfinished
        // syllable or numeric separator with the next keys.
        public int Formed;
        string formedKeys = "";
        string Keys => Formed == 0 ? Raw : formedKeys + Raw[Formed..];
        public Reading Reading = new("", "");
        public Frame Last = new("", []);
        bool provisional;
        public Converter.Work? Job;
        // Keep trailing punctuation out of the reading and its asynchronous analysis.
        public string Stop = "";
        public bool HasText => Raw.Length != 0 || Stop.Length != 0;
        static bool IsKana(string text) => text.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー');
        static readonly string[] marks = WindowsCandidates.Exclamations;
        int MarkIndex => Stop.Length == 0 ? -1 : Array.FindIndex(marks, m => Stop.EndsWith(m, StringComparison.Ordinal));
        public bool HasMark => MarkIndex >= 0;
        bool choosingMark;
        public bool Entered;
        public char Override;
        // Shift moves the selected clause while the anchor stays in place.
        int selected = -1, anchor = -1, targetEnd;
        (Frame Frame, int Anchor, int Selected)? joined;
        int TargetStart => Math.Min(anchor, selected);
        Part? target;
        readonly Queue<(char Key, string Kana)> requests = new();
        bool continuing;
        Task<IReadOnlyList<string>>? candidates;
        int firstStep;
        public bool Pending => Job != null || candidates != null;
        public bool Choosing => choosingMark || !continuing && (target != null || requests.Count != 0);
        public bool WaitingForChoice => requests.Count != 0 || candidates != null;
        public long ChoiceStarted { get; private set; }

        // Space can edit ! immediately, even while a word choice is still queued.
        // Horizontal arrows always enter the text when there is a word to edit.
        public bool TryChooseMark(char key)
        {
            if (Choosing && !choosingMark) return false;
            int index = MarkIndex;
            if (index < 0) return false;
            if (key is ExtendLeft or ExtendRight || Raw.Length != 0 && key is Left or Right or NextClause or PreviousClause)
            {
                choosingMark = false;
                return false;
            }
            int pick = key switch
            {
                ' ' or Down => ConversionNavigation.Cycle(index, marks.Length, 1),
                Previous or Up => ConversionNavigation.Cycle(index, marks.Length, -1),
                >= FirstCandidate and <= LastCandidate => key - FirstCandidate,
                _ => index
            };
            if (pick >= 0 && pick < marks.Length)
            {
                Stop = Stop[..^marks[index].Length] + marks[pick];
                choosingMark = true;
            }
            return true;
        }

        public void Schedule(Converter converter)
        {
            if (!WaitingForChoice) Start(converter, Reading.Kana);
        }

        void Start(Converter converter, string kana)
        {
            if (Job?.Kana == kana) return;
            Job?.Cancel();
            Job = kana == Last.Kana && !provisional ? null : converter.Schedule(kana, Last, Keys);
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
                // The editor's one-click shortcuts select a row before the menu opens.
                if (request is >= FirstCandidate and <= LastCandidate && !Choosing)
                    requests.Enqueue((Left, Reading.Kana));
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
                    joined = null;
                    selected = anchor = -1;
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
            if (Stop.Length != 0)
            {
                LeaveChoices(extend: true);
                Stop = Stop[..StringInfo.ParseCombiningCharacters(Stop)[^1]];
                return;
            }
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
            // Reopen a separator whose interpretation depends on the digits just edited.
            formedKeys = Romaji.KeysForPrefix(Keys, kana, latin);
            int reopen = 0;
            if (tail.Length == 0 && !Romaji.IsAddress(formedKeys, latin))
            {
                if (formedKeys is [.., >= '0' and <= '9', '.'])
                {
                    Stop = "。";
                    kana = kana[..^1];
                    formedKeys = formedKeys[..^1];
                }
                var prefix = formedKeys.AsSpan().TrimEnd("0123456789");
                if (prefix is [.., >= '0' and <= '9', ',' or '/'])
                    reopen = formedKeys.Length - prefix.Length + 1;
            }
            Formed = kana.Length - reopen;
            Raw = kana[..Formed] + formedKeys[^reopen..] + tail;
            formedKeys = formedKeys[..^reopen];
            if (reopen != 0) kana = Romaji.Parse(Raw, true, latin, Formed).Kana;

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
                // A fast deletion can expose a closing bracket before its pair was analyzed.
                provisional = fragment.EndsWith('」');
                if (fragment == "「")
                    parts.Add(Brackets.Literal(fragment, Last.Parts.ElementAtOrDefault(parts.Count) is
                        { Kind: PartKind.Bracket, Kana: "「」" } pair ? pair.Pick : 0));
                else parts.Add(new(fragment, [fragment], 0) { Kind = IsKana(fragment) ? PartKind.Word : PartKind.Fixed });
            }
            Reading = new(kana, tail);
            Last = new(kana, parts.ToArray());
        }

        public void LeaveChoices(bool extend = false)
        {
            choosingMark = false;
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
            joined = null;
            selected = anchor = -1;
        }

        public (Part? Choice, int Start, int Length) Choice(int prefix, int end)
        {
            if (choosingMark || !Choosing && HasMark)
            {
                var mark = new Part("!", marks, MarkIndex, marks.Length);
                return choosingMark ? (mark, end - mark.Value.Length, mark.Value.Length) : (mark, 0, 0);
            }
            if (continuing || Last.Kana != Reading.Kana || Override != 0) return default;
            if (target == null)
            {
                // Before selection, one-click buttons require an unambiguous target.
                if (Choosing) return default;
                if (Last.Parts is [.., { Kind: PartKind.Bracket } bracket]) return (bracket, 0, 0);
                var (first, many) = ConversionNavigation.Targets(Last.Parts, static p => p.Selectable);
                if (many || first < 0 || Last.Parts[first].Forms.Length < 2) return default;
                // The shortcut buttons address the same rows as the full menu.
                var word = Last.Parts[first];
                return (word.HasFullList ? word : word.WithOptions([], word.Value), 0, 0);
            }
            var choice = candidates == null ? target : null;
            for (int i = 0; i < TargetStart; i++) prefix += Last.Parts[i].Value.Length;
            return (choice, prefix, target.Value.Length);
        }

        void Pick(int delta)
        {
            int pick = ConversionNavigation.Cycle(target!.Pick, target.Forms.Length, delta);
            if (pick < 0) return;
            // Keep the displayed spelling from before the first choice, including
            // an AI decision. Reopening a clause must not promote a preview.
            target = target with { Pick = pick, BeforeChoice = target.BeforeChoice ?? target.Value };
            // Browsing alone never changes segmentation. Only replace the chosen
            // reading span, even if a background scorer still holds the old frame.
            if (anchor != selected) joined = (Last, anchor, selected);
            selected = anchor = TargetStart;
            Last = Last with { Parts = [.. Last.Parts.AsSpan(0, selected), target, .. Last.Parts.AsSpan(targetEnd)] };
            if (target.Kind == PartKind.Bracket) Brackets.Match(Last.Parts, selected);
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
            if (Override != 0 && key is Left or Right) return;
            var action = key switch
            {
                Left or ExtendLeft => ConversionKey.Left,
                Right or ExtendRight => ConversionKey.Right,
                NextClause => ConversionKey.NextClause,
                PreviousClause => ConversionKey.PreviousClause,
                ' ' or Down => ConversionKey.Space,
                Previous or Up => ConversionKey.PreviousCandidate,
                _ => throw new ArgumentOutOfRangeException(nameof(key))
            };
            (int Index, int Delta) Move(int from)
            {
                if (from < 0 && action is ConversionKey.Space or ConversionKey.PreviousCandidate)
                {
                    if (Last.Parts is [.., { Kind: PartKind.Bracket }])
                        return (Last.Parts.Length - 1, action == ConversionKey.Space ? 1 : -1);
                    return ConversionNavigation.Move(Last.Parts, from, action, static p => p.Selectable && p.Kind != PartKind.Bracket);
                }
                return ConversionNavigation.Move(Last.Parts, from, action, static p => p.Selectable);
            }
            // A Shift selection may end on a particle or a digit. Ordinary
            // navigation still addresses only the editable words inside it.
            int active = selected;
            if (anchor != selected)
            {
                int first = TargetStart, count = targetEnd - first;
                active = key == Left || key != Right && selected < anchor
                    ? Array.FindIndex(Last.Parts, first, count, static p => p.Selectable)
                    : Array.FindLastIndex(Last.Parts, targetEnd - 1, count, static p => p.Selectable);
                if (key is Left or Right)
                {
                    Select(converter, active, active);
                    return;
                }
            }
            var (next, delta) = Move(active);
            if (next < 0)
            {
                if (!continuing && HasMark && key is Left or Right or NextClause or PreviousClause) choosingMark = true;
                else if (key is ' ' or Previous)
                    Override = Override switch { Hiragana => Katakana, Katakana => '\0', _ => Hiragana };
                return;
            }
            if (key is ExtendLeft or ExtendRight)
            {
                if (Override == Latin) return;
                if (Override is Hiragana or Katakana)
                {
                    // Preserve the visible F6/F7 spelling as the starting point
                    // for each clause without turning the script change into a correction.
                    Last = Last with { Parts = Array.ConvertAll(Last.Parts, p =>
                    {
                        if (p.Kind == PartKind.Bracket) return Brackets.Literal(p.Kana);
                        string value = Override == Hiragana ? p.Kana : Romaji.Katakana(p.Kana);
                        return p with { Forms = p.Selectable ? [value, ..p.Forms] : [value],
                            Pick = 0, CandidateStart = 0, BeforeChoice = null };
                    }) };
                }
                bool left = key == ExtendLeft;
                // Reversing Shift must still shrink a range after cycling its menu.
                if (joined is { } prior && left == (prior.Selected > prior.Anchor))
                    (Last, anchor, selected) = prior;

                int from = selected < 0 ? next : selected;
                if (selected < 0)
                {
                    // From the caret, include a trailing particle or leading digit.
                    int edge = Adjacent(from, !left);
                    if (JoinReading(edge) != null && !Last.Parts[edge].Selectable)
                    {
                        Select(converter, edge, from);
                        if (selected >= 0) return;
                    }
                }
                next = Adjacent(from, left);
                if (JoinReading(next) != null)
                {
                    if (next == anchor && !Last.Parts[next].Selectable)
                        Select(converter, from, from);
                    else Select(converter, selected < 0 ? from : anchor, next);
                }
                // An empty selection hands the arrow to the host and commits.
                // Keep the starting clause if there's no joinable neighbor.
                if (selected < 0 && IsKana(Last.Parts[from].Kana))
                    Select(converter, from, from);
                return;
            }
            if (target != null && next == active)
            {
                if (delta != 0) Pick(delta);
                return;
            }
            Select(converter, next, next, delta);
        }

        // Inflections belong to their verb. Standalone particles after nouns
        // are individual Shift stops even though plain arrows skip them.
        int Adjacent(int from, bool left)
        {
            if (!left)
            {
                Last.Clause(from, out int end);
                return end;
            }
            int head = from - 1;
            while (head >= 0 && Last.Parts[head].Kind == PartKind.Continuation) head--;
            return head >= 0 && Last.Parts[head].Kind == PartKind.Phrase ? head : from - 1;
        }

        string? JoinReading(int index)
        {
            if (index < 0 || index >= Last.Parts.Length) return null;
            var part = Last.Parts[index];
            if (part.IsRange) return part.RangeKana;
            if (part.Selectable || part.Kind == PartKind.Continuation) return IsKana(part.Kana) ? part.Kana : null;
            if (part.Kana is not [var digit] || part.Value != part.Kana ||
                WindowsJapanese.DigitReading(digit) is not { } reading) return null;
            int at = 0;
            for (int i = 0; i < index; ++i) at += Last.Parts[i].Kana.Length;
            return WindowsJapanese.IsolatedDigit(Last.Kana, at) ? reading : null;
        }

        void Select(Converter converter, int origin, int next, int delta = 0)
        {
            var word = Last.Clause(Math.Max(origin, next), out int end);
            if (origin != next)
            {
                // Include inflections and intervening particles, but never cross
                // a fixed spelling, a separator or a literal Latin token.
                int start = Math.Min(origin, next);
                var span = Last.Parts[start..end];
                var reading = new StringBuilder();
                for (int i = start; i < end; ++i)
                {
                    if (JoinReading(i) is not { } kana) return;
                    reading.Append(kana);
                }
                word = new(string.Concat(span.Select(p => p.Kana)), [string.Concat(span.Select(p => p.Value))], 0)
                    { RangeKana = reading.ToString() };
            }
            Override = '\0';
            anchor = origin;
            selected = next;
            targetEnd = end;
            target = word;
            joined = null;
            // A learned pair must not hide the rest of the Windows list, even
            // for names and inflected words. Full lists and literal keys need no lookup.
            if (target.HasFullList)
            {
                if (delta != 0) Pick(delta);
                return;
            }

            candidates = target.IsRange ? converter.RangeCandidates(target) : converter.Candidates(target.Kana);
            firstStep = delta;
        }
    }

    readonly List<Sentence> sealedLines = [];
    readonly List<ManualCorrection> committedChoices = [], liveChoices = [];
    Sentence current = new();
    public bool Active => current.HasText || sealedLines.Count > 0;
    public bool Submitted => !current.HasText && sealedLines is [.., { Entered: true }];
    // A registered token inside an address (e.g. github.com) isn't a word to edit.
    public bool PassVerticalArrows => !current.Choosing && !current.HasMark &&
        (current.Raw.All(char.IsAsciiDigit) || Romaji.IsAddress(current.Raw, converter.Latin) ||
         !current.Pending && current.Reading.Tail.Length == 0 && !current.Last.Parts.Any(p => p.Selectable));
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

    void Seal()
    {
        Schedule(true);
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
                if (!current.HasText)
                {
                    if (sealedLines.Count == 0) break;
                    if (sealedLines[^1].Entered)
                    {
                        // Delete from the visible text, without reopening a
                        // sentence already accepted by Enter for conversion.
                        var last = sealedLines[^1];
                        last.Backspace(converter.Latin);
                        if (!last.HasText) sealedLines.RemoveAt(sealedLines.Count - 1);
                        break;
                    }
                    // The preceding sentence may still be waiting for scoring.
                    current = sealedLines[^1];
                    sealedLines.RemoveAt(sealedLines.Count - 1);
                }
                current.Backspace(converter.Latin);
                break;
            case '\r': case Release:
                if (current.HasText) Seal();
                foreach (var line in sealedLines) line.Entered = true;
                break;
            case '.': case '?': case '!': case ',':
                if (current.Stop.Length == 0 && Romaji.IsAddress(current.Raw + key, converter.Latin)) goto default;
                current.LeaveChoices(extend: true);
                Schedule(true);
                current.Stop += key switch { '.' => "。", '?' => "？", '!' => "！", _ => "、" };
                break;
            case Hiragana: case Katakana: case Latin:
                current.LeaveChoices();
                Schedule(true);
                current.Override = key;
                break;
            case Up or Down or ExtendLeft or ExtendRight when PassVerticalArrows: break;
            case ExtendLeft: case ExtendRight:
            case ' ': case Previous: case NextClause: case PreviousClause: case Left: case Right: case Up: case Down:
            case >= FirstCandidate and <= LastCandidate:
                if (current.TryChooseMark(key)) break;
                Schedule(true);
                current.Collect(converter, 120, key);
                break;
            default:
                if (key < ' ' || key > '~') throw new ArgumentOutOfRangeException(nameof(key));
                // Only the following digit distinguishes a decimal point from a sentence end.
                if (current.Stop == "。" && current.Raw is [.., >= '0' and <= '9'] && char.IsAsciiDigit(key))
                {
                    current.Raw += '.';
                    current.Stop = "";
                }
                if (current.Stop.Any(c => c != '、') || current.Reading.Kana.Length >= 72) Seal();
                current.LeaveChoices(extend: true);
                // A comma belongs to the same context once typing continues.
                if (current.Stop.Length != 0)
                {
                    current.Raw += new string(',', current.Stop.Length);
                    current.Stop = "";
                }
                current.Raw += key;
                current.Override = '\0';
                Schedule(false);
                break;
        }

        StringBuilder committed = new(), live = new();
        // Starting the next sentence seals the previous one. Commit only a
        // contiguous prefix, in input order, even when scoring finishes late.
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
            if (line.Pending && key != Release && (line.WaitingForChoice ||
                (line.Entered ? line.Override == 0 && converter.HasModel : sealedLines.Count < 4))) break;
            line.Job?.Cancel();
            committed.Append(line.Render(committedChoices));
            sealedLines.RemoveAt(0);
        }
        liveChoices.Clear();
        foreach (var line in sealedLines) live.Append(line.Render(liveChoices));
        int prefix = live.Length;
        live.Append(current.Render(liveChoices));
        var (choice, start, length) = current.Choice(prefix, live.Length);
        if (length == 0) start = prefix;
        if (!deferLearning) Confirm();
        return new(committed.ToString(), live.ToString(), current.Pending || sealedLines.Count > 0,
            current.Reading.Kana + current.Reading.Tail + current.Stop, choice?.Forms ?? [], choice?.Pick ?? -1, start, length,
            current.Choosing);
    }

    public void Dispose() => Reset();
}
