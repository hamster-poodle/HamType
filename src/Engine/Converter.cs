using System.Collections.Concurrent;
using System.Text;
using Hamster.Spelling;

namespace HamType;

internal enum PartKind { Fixed, Word, Phrase, Continuation, Bracket }

public sealed record Part(string Kana, string[] Forms, int Pick, int CandidateStart = 0)
{
    internal PartKind Kind { get; init; }
    internal bool Common { get; init; }
    internal bool InExpression { get; init; }
    // An isolated digit and a joined phrase can have a separate, non-learnable
    // reading. Kana always indexes the original input.
    internal string? RangeKana { get; init; }
    internal bool IsRange => RangeKana != null;
    internal string? BeforeChoice { get; init; }
    // Different readings of the same keys are not homophones. Joining them
    // in the shared dictionary would also affect explicit tan'i and dictation.
    internal bool ShouldLearn => Kind != PartKind.Bracket && !IsRange && BeforeChoice != null && WindowsJapanese.CanLearn(Kana, BeforeChoice, Value);
    internal bool Selectable => Forms.Length > 1 || Kind is PartKind.Word or PartKind.Phrase;
    internal bool HasFullList => CandidateStart == Forms.Length;
    public string Value => Forms[Pick];
    public bool Rankable => !InExpression && BeforeChoice == null && Forms.Length - CandidateStart > 1;

    internal Part WithOptions(IReadOnlyList<string> options, string selected)
    {
        var forms = WindowsCandidates.Menu(RangeKana ?? Kana, selected, Forms, options);
        if (forms.Length > 64) Array.Resize(ref forms, 64); // TSF click indices
        return new(Kana, forms, Array.IndexOf(forms, selected), forms.Length) { RangeKana = RangeKana };
    }
}

public sealed record Frame(string Kana, Part[] Parts, bool Ranked = false)
{
    public string Text => string.Concat(Parts.Select(p => p.Value));
    internal static Frame Literal(string kana) => new(kana, [new(kana, [kana], 0)]);

    internal static Frame Editable(string kana, Part[] parts)
    {
        // Recheck the whole reading after deletion: "3回" can become a literal "3".
        bool japanese = kana.AsSpan().ContainsAnyInRange('ぁ', 'ゖ');
        for (int i = 0, at = 0; i < parts.Length; at += parts[i].Kana.Length, i++)
        {
            var part = parts[i];
            if (part.Kana is not [var c] || part.Value != part.Kana) continue;
            // Romaji renders date separators in 2026-1-3 as ー.
            if (c == 'ー' && at > 0 && at + 1 < kana.Length &&
                char.IsDigit(kana[at - 1]) && char.IsDigit(kana[at + 1]))
                parts[i] = new(part.Kana, [part.Kana], 0);
            if (!char.IsDigit(c)) continue;
            if (japanese && WindowsJapanese.IsolatedDigit(kana, at) && WindowsCandidates.DigitMenu(c) is { Length: > 0 } menu)
                parts[i] = new(part.Kana, menu, menu.Length - 1, menu.Length) { RangeKana = menu[0] };
            else if (part.IsRange) parts[i] = new(part.Kana, [part.Kana], 0);
        }
        return new(kana, parts);
    }

    // Space and automatic ranking must query exactly the same reading, e.g.
    // はかる for 図 + る, but just しんど for 震度 + を.
    internal Part Clause(int index, out int end)
    {
        end = index + 1;
        var head = Parts[index];
        if (head.Kind != PartKind.Phrase) return head;
        while (end < Parts.Length && Parts[end].Kind == PartKind.Continuation) end++;
        if (end == index + 1) return head;
        var span = Parts[index..end];
        return new(string.Concat(span.Select(p => p.Kana)), [string.Concat(span.Select(p => p.Value))], 0);
    }
}

// Windows can return ordinary kanji while the model is loading or scoring an earlier sentence.
public sealed class Converter : IDisposable
{
    readonly BlockingCollection<Action<WindowsJapanese?>> queue = new();
    readonly record struct Query(int Start, int End, Part Word, IReadOnlyList<string> Options);
    readonly BlockingCollection<(Work Work, Frame Preview, List<Query> Queries)> scoring = new();
    readonly WindowsCandidates dictionary = new();
    readonly WordBook book;
    ConversionSettings settings = new();
    DateTime settingsAt;
    readonly string models;
    readonly Thread worker, scorer;
    readonly TaskCompletionSource<bool> languageReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource<bool> modelReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<bool> Ready { get; }
    public bool HasJapanese { get; private set; }
    public bool HasModel { get; private set; }
    internal IReadOnlyList<string> Latin => book.Latin;
    public Converter(WordBook? words = null, string? modelDir = null)
    {
        book = words ?? new WordBook();
        models = modelDir ?? Path.Combine(AppContext.BaseDirectory, "models");
        worker = new Thread(Run) { IsBackground = true, Name = "HamType conversion" };
        scorer = new Thread(Score) { IsBackground = true, Name = "HamType mmBERT" };
        worker.SetApartmentState(ApartmentState.STA);
        Ready = WaitForBoth();
        worker.Start();
        scorer.Start();
    }

    async Task<bool> WaitForBoth()
    {
        await Task.WhenAll(languageReady.Task, modelReady.Task).ConfigureAwait(false);
        return HasModel && HasJapanese;
    }

    internal Task<IReadOnlyList<string>> Candidates(string kana) => dictionary.Lookup(kana);

    internal async Task<IReadOnlyList<string>> RangeCandidates(Part range)
    {
        string kana = range.RangeKana!;
        // Try each ambiguous nn + vowel boundary separately. Preserve the
        // Windows list for the original reading as well as the alternate.
        var original = Candidates(kana);
        List<string> choices = [], remaining = [];
        for (int i = 1; i < kana.Length; i++)
        {
            if (kana[i - 1] != 'ん') continue;
            int vowel = "なにぬねの".IndexOf(kana[i]);
            if (vowel < 0) continue;
            string reading = kana[..i] + "あいうえお"[vowel] + kana[(i + 1)..];
            var forms = await Candidates(reading).ConfigureAwait(false);
            // Keep both readings on the first page (after kana and the current spelling).
            choices.AddRange(forms.Take(2));
            choices.Add(reading);
            remaining.AddRange(forms.Skip(2));
        }
        // A learned pair can span two independently editable words.
        if (book.Candidates(kana, range.Value) is { } personal) choices.AddRange(personal);
        var formsForInput = await original.ConfigureAwait(false);
        return choices.Count == 0 ? formsForInput : [.. choices, .. formsForInput, .. remaining];
    }

    internal sealed class Work(string kana, Part[]? previous, string? keys)
    {
        public readonly string Kana = kana;
        public readonly Part[]? Previous = previous;
        public readonly string? Keys = keys;
        readonly CancellationTokenSource cancellation = new();
        public bool Cancelled => cancellation.IsCancellationRequested;
        public CancellationToken Token => cancellation.Token;
        public void Cancel() => cancellation.Cancel();
        public volatile Frame? Preview;
        public readonly TaskCompletionSource<Frame> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    internal Work Schedule(string kana, Frame? previous = null, string? keys = null)
    {
        Work work = new(kana, previous?.Parts.Any(p => p.BeforeChoice != null) == true ? previous.Parts : null, keys);
        if (kana.Length == 0) work.Result.SetResult(new("", []));
        else queue.Add(japanese => Process(japanese, work));
        return work;
    }

    // File I/O stays off the keystroke/pipe thread. The same worker refreshes
    // the index, so a following conversion sees this change in FIFO order.
    internal void Learn(ManualCorrection[] corrections) => queue.Add(_ => book.Learn(corrections));

    public Task<Frame> ConvertAsync(string kana) => Schedule(kana).Result.Task;

    Part[] Automatic(WindowsJapanese? japanese, string kana, Work? work = null)
    {
        var parts = Analyze(japanese, kana, work);
        // Windows splits 二重 / 鍵 / かっこ. Keep the normal text until the user chooses a symbol.
        if (Brackets.Named(kana) is { Length: > 0 } symbols && parts.All(p => p.Kind != PartKind.Fixed || p.Selectable))
        {
            string display = string.Concat(parts.Select(p => p.Value));
            string[] personal = parts.Length == 1 ? parts[0].Forms : [];
            return [new(kana, [display, ..symbols, ..personal], 0) { InExpression = true }];
        }
        for (int i = 1; i < parts.Length; i++)
        {
            // The い belongs to the comparison. Keep Windows' 半値 instead
            // of rescoring it as a name (半根) in this short context.
            if (parts[i - 1] is { Kana: "はんね", Value: "半値", Forms.Length: 1 } price && parts[i].Value is "以下" or "以上")
                parts[i - 1] = price with { Common = false };
        }
        if (!kana.Contains("てんぶ", StringComparison.Ordinal)) return parts;

        // Windows has no 天賦 under this reading. Offer whole-word spellings
        // even before のさい is typed. Fixed and longer entries already won.
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] is not { Kana: "てんぶ", Selectable: true } word) continue;
            string value = i + 1 < parts.Length && parts[i + 1].Kana == "てんのう" ? "天武" : word.Value;
            string[] forms = [.. new[] { value, "天賦", "天部", "天武" }.Concat(word.Forms).Distinct()];
            parts[i] = new("てんぶ", forms, 0) { Kind = PartKind.Word, InExpression = true };
        }
        return parts;
    }

    Part[] Analyze(WindowsJapanese? japanese, string kana, Work? work)
    {
        if (japanese == null) return book.Match([new(kana, kana)]);
        var words = japanese.Convert(kana);
        // Only the ambiguous keystrokes hannei can stand for はんえい.
        // Explicit han'nei and hannnei have the same kana but keep the ナ row.
        HashSet<int>? hannei = null;
        if (work?.Keys is { } keys && kana.Contains("はんねい", StringComparison.Ordinal) && keys.Contains("hannei", StringComparison.Ordinal))
        {
            List<(int Key, int Kana)> boundaries = [];
            Romaji.Parse(keys, true, Latin, 0, boundaries);
            hannei = boundaries.Where(b => keys.AsSpan(b.Key).StartsWith("hannei", StringComparison.Ordinal))
                .Select(b => b.Kana).ToHashSet();
            // A chosen prefix such as ハ must not leave んねい to be parsed
            // in isolation. Keep the original segmentation around that edit.
            int offset = 0;
            foreach (var part in work.Previous ?? [])
            {
                if (part.BeforeChoice != null)
                    hannei.RemoveWhere(start => start < offset + part.Kana.Length && start + 4 > offset);
                offset += part.Kana.Length;
            }
        }
        if (hannei == null && !kana.Contains("たんに", StringComparison.Ordinal)) return book.Match(words);

        // Require both word boundaries. Windows may split たん + に before
        // a verb, but 簡単に and 担任 must keep their original segmentation.
        char[]? alternate = null;
        for (int i = 0, at = 0; i < words.Count; i++)
        {
            if (words[i].Reading == "たんに" ||
                words[i].Reading == "たん" && i + 1 < words.Count && words[i + 1].Reading == "に")
            {
                alternate ??= kana.ToCharArray();
                alternate[at + 2] = 'い';
            }
            else if (hannei?.Contains(at) == true && kana.AsSpan(at).StartsWith("はんねい", StringComparison.Ordinal))
            {
                // Keep 半値 + 以下/以上 intact. A following particle or する
                // can also be misread as part of ネイト or 意思.
                int end = at;
                for (int j = i; end < at + 4; j++) end += words[j].Reading.Length;
                if (end == at + 4 || kana[at + 4] is 'と' or 'し')
                {
                    alternate ??= kana.ToCharArray();
                    alternate[at + 2] = 'え';
                }
            }
            at += words[i].Reading.Length;
        }
        if (alternate == null) return book.Match(words);

        // Analyze the whole sentence: even the verb in 単位を取る depends
        // on the noun. Restore input offsets before dictionary matching and
        // manual edits. If the second parse crosses a boundary, keep the first.
        var parsed = japanese.Convert(new string(alternate));
        for (int i = 0, at = 0; i < parsed.Count; i++)
        {
            var word = parsed[i];
            var original = kana.Substring(at, word.Reading.Length);
            at += word.Reading.Length;
            if (original == word.Reading) continue;
            if (original == "はんねい" && word is { Reading: "はんえい", Value: "反映" or "繁栄" })
            {
                parsed[i] = word with { Reading = original };
                continue;
            }
            if (original != "たんに" || word.Reading != "たんい") return book.Match(words);
            // A plain noun can form a compound (単位時間); a verbal noun
            // (説明する), verb or adjective can begin a predicate.
            bool predicate = i + 1 < parsed.Count && parsed[i + 1] is
                { StartsPhrase: true, Pos: 101 or >= 200 and <= 305 };
            parsed[i] = word with { Reading = original, Value = predicate ? "単に" : "単位" };
        }
        var parts = book.Match(parsed);
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] is { Kana: "はんねい", Value: "反映" or "繁栄", Kind: PartKind.Word } joined)
            {
                parts[i] = joined with { Forms = ["反映", "繁栄"], Pick = joined.Value == "繁栄" ? 1 : 0, RangeKana = joined.Kana };
                continue;
            }
            if (parts[i] is not { Kana: "たんに", Kind: PartKind.Word or PartKind.Phrase }) continue;
            // A bound particle requires the noun even if the model prefers
            // the adverb. Both spellings remain available for manual edits.
            bool bound = i + 1 < parts.Length && parts[i + 1].Kind == PartKind.Continuation;
            parts[i] = new("たんに", ["単位", "単に"], parts[i].Value == "単に" ? 1 : 0, bound ? 1 : 0);
        }
        return parts;
    }

    Frame Convert(WindowsJapanese? japanese, Work work)
    {
        var sentence = Automatic(japanese, work.Kana, work);
        if (work.Previous == null) return Finish(sentence);

        // Overlay choices on the full analysis. Re-converting the gap between
        // two names in isolation can turn the honorific and particle さんと into 三都.
        Dictionary<int, int> boundaries = new() { [0] = 0 };
        int position = 0;
        for (int i = 0; i < sentence.Length; i++)
        {
            position += sentence[i].Kana.Length;
            boundaries[position] = i + 1;
        }
        List<Part> parts = [];
        void Append(int from, int to)
        {
            if (from == to) return;
            // Only a word crossing a manual boundary requires a new segmentation.
            if (boundaries.TryGetValue(from, out int first) && boundaries.TryGetValue(to, out int last))
                parts.AddRange(sentence[first..last]);
            else parts.AddRange(Automatic(japanese, work.Kana[from..to]));
        }
        int start = 0, offset = 0;
        foreach (var part in work.Previous)
        {
            if (!work.Kana.AsSpan(offset).StartsWith(part.Kana, StringComparison.Ordinal)) break;
            if (part.BeforeChoice != null)
            {
                Append(start, offset);
                parts.Add(part);
                start = offset + part.Kana.Length;
            }
            offset += part.Kana.Length;
        }
        Append(start, work.Kana.Length);
        return Finish(parts.ToArray());

        Frame Finish(Part[] result)
        {
            // Group a standalone ん after applying manual choices and the
            // dictionary, both of which can replace は in は / ん / ねい.
            for (int i = 1; i < result.Length; i++)
            {
                if (result[i] is not { Kind: PartKind.Phrase, Kana: "ん" }) continue;
                var head = result[i - 1];
                if (head.Kind != PartKind.Phrase && !(head.Selectable && head.Kana is [>= 'ぁ' and <= 'ゖ'])) continue;
                result[i - 1] = head with { Kind = PartKind.Phrase };
                result[i] = result[i] with { Kind = PartKind.Continuation };
            }
            if (work.Kana.Contains('「')) Brackets.Match(result);
            return Frame.Editable(work.Kana, result);
        }
    }

    // The settings UI and IME run independently. Check only for ambiguous words,
    // on the conversion thread, so a change works without restarting the IME.
    bool UseContext()
    {
        try
        {
            var modified = File.GetLastWriteTimeUtc(book.Preferences);
            if (modified != settingsAt)
            {
                settings = ConversionSettings.Read(book.Preferences);
                settingsAt = modified;
            }
        }
        catch (Exception ex) when (WordBook.IsDataError(ex)) { }
        return settings.UseContext;
    }

    void Run()
    {
        WindowsJapanese? japanese = null;
        try
        {
            try
            {
                japanese = new WindowsJapanese();
                // Switching between the two Windows dictionary APIs reopens
                // their backing data. Warm the one used on the first key last.
                dictionary.Ready.Wait(100);
                japanese.Convert("かな");
                HasJapanese = true;
            }
            catch (Exception) { /* Keep the original kana on PCs without the Japanese language feature. */ }
            languageReady.SetResult(HasJapanese);
            foreach (var process in queue.GetConsumingEnumerable()) process(japanese);
        }
        finally
        {
            scoring.CompleteAdding();
            japanese?.Dispose();
        }
    }

    void Process(WindowsJapanese? japanese, Work work)
    {
        if (work.Cancelled) { work.Result.TrySetCanceled(); return; }
        try
        {
            book.Refresh();
            if (work.Cancelled) { work.Result.TrySetCanceled(); return; }
            var frame = Convert(japanese, work);
            if (!work.Cancelled && (!modelReady.Task.IsCompleted || HasModel) &&
                frame.Parts.Any(p => p.Rankable || Eligible(p, work.Kana.Length)) && UseContext())
            {
                work.Preview = frame;
                _ = Prepare(work, frame);
            }
            else work.Result.SetResult(frame);
        }
        catch (Exception) { work.Result.SetResult(Frame.Literal(work.Kana)); }
    }

    // Run Windows lookups between the two workers. A late answer must neither
    // block the scorer for other sentences nor drop a word from this one.
    async Task Prepare(Work work, Frame frame)
    {
        // Score the combined noun as a homophone of はんえい. The original
        // はんねい spellings belong only in the manual menu.
        async Task<Query> Lookup(int start, int end, Part word) =>
            new(start, end, word, word.IsRange ? word.Forms : await Candidates(word.Kana).ConfigureAwait(false));
        try
        {
            List<Task<Query>> queries = [];
            for (int i = 0; i < frame.Parts.Length; i++)
            {
                work.Token.ThrowIfCancellationRequested();
                if (!Eligible(frame.Parts[i], frame.Kana.Length)) continue;
                var word = frame.Clause(i, out int end);
                if (word.Kana.Length is < 2 or > 16 || frame.Kana.Length - word.Kana.Length < 2) continue;
                queries.Add(Lookup(i, end, word));
            }
            var ready = await Task.WhenAll(queries).WaitAsync(work.Token).ConfigureAwait(false);
            scoring.Add((work, frame, [.. ready]));
        }
        catch (OperationCanceledException) when (work.Cancelled) { work.Result.TrySetCanceled(); }
        catch (Exception) { work.Result.TrySetResult(frame); } // Lookup failed or the converter closed.
    }

    void Score()
    {
        SpellingModel? model = null;
        try
        {
            model = new SpellingModel(models);
            HasModel = true;
        }
        catch (Exception) { /* Windows conversion and manual choices stay available. */ }
        modelReady.SetResult(HasModel);
        using (model)
        foreach (var (work, preview, queries) in scoring.GetConsumingEnumerable())
        {
            if (work.Cancelled) { work.Result.TrySetCanceled(); continue; }
            var result = preview;
            if (model != null)
            {
                try { result = Rank(model, preview, work, queries); }
                catch (Exception) { result = work.Preview ?? preview; }
            }
            work.Result.SetResult(result);
        }
    }

    static bool Eligible(Part p, int length) => p.Common && p.BeforeChoice == null &&
        length - p.Kana.Length >= 2 &&
        p.Value.Length > 0 && p.Value[0] is >= '一' and <= '鿿';

    static Frame Rank(SpellingModel model, Frame preview, Work work, List<Query> queries)
    {
        var parts = preview.Parts;
        // A registered pair of ordinary homophones doesn't need two model
        // passes if Space also returned every member. Keep names, custom
        // spellings and incomplete lookups on the personal path.
        var ordinary = queries.Where(q => q.Word.Rankable && q.Word.Common && q.Word.Forms.All(t =>
            t.Length == q.Word.Value.Length && t.All(c => c is >= '一' and <= '鿿') &&
            (t == q.Word.Value || q.Options.Contains(t))))
            .Select(q => q.Start).ToHashSet();
        var frame = RankRegistered(model, preview, ordinary, work.Token);
        work.Preview = frame;
        if (queries.Count == 0 || work.Cancelled) return frame;
        List<Slot> slots = [];
        int at = 0, start = 0;
        // Keep fixed terms and non-dictionary corrections out of the pass.
        // Use the original offsets: an earlier registered name may be shorter.
        queries.RemoveAll(q =>
        {
            while (at < q.Start) start += parts[at++].Value.Length;
            string preferred = parts[q.Start].Pick == frame.Parts[q.Start].Pick ? q.Word.Value : frame.Parts[q.Start].Value;
            var slot = WindowsCandidates.Homophones(start, q.Word.Value, preferred, q.Options);
            if (slot == null) return true;
            slots.Add(slot);
            return false;
        });
        // Rebuild from the original offsets for both the compound preview
        // and the final sentence, even when a phrase replaces several parts.
        Frame Apply(int[] picks)
        {
            List<Part>? updated = null;
            for (int i = picks.Length - 1; i >= 0; i--)
            {
                var q = queries[i];
                var choice = slots[i].Candidates[picks[i]];
                if (choice == (q.End > q.Start + 1 ? q.Word.Value : frame.Parts[q.Start].Value)) continue;
                updated ??= frame.Parts.ToList();
                updated.RemoveRange(q.Start, q.End - q.Start);
                updated.Insert(q.Start, q.Word.IsRange
                    ? q.Word with { Pick = Array.IndexOf(q.Word.Forms, choice) }
                    : q.Word.WithOptions(q.Options, choice));
            }
            return updated != null ? frame with { Parts = updated.ToArray(), Ranked = true } :
                ordinary.Count > 0 ? frame with { Ranked = true } : frame;
        }
        var picks = model.ChooseHomophones(preview.Text, slots, work.Token, partial => work.Preview = Apply(partial));
        return picks == null ? frame : Apply(picks);
    }

    static Frame RankRegistered(SpellingModel model, Frame frame, HashSet<int> ordinary, CancellationToken cancellation)
    {
        List<Slot> slots = [];
        List<int> indices = [];
        var text = new StringBuilder();
        int context = frame.Parts.Where(p => !p.Rankable).Sum(p => p.Value.Count(char.IsLetterOrDigit));
        for (int i = 0; i < frame.Parts.Length; i++)
        {
            var p = frame.Parts[i];
            if (p.Rankable && !ordinary.Contains(i))
            {
                // A typed reading may be registered even when Windows chose a different spelling.
                // Put a registered placeholder at the mask and keep the Windows result as the fallback.
                var candidates = p.CandidateStart == 0 ? p.Forms : p.Forms[p.CandidateStart..];
                string source = p.Value;
                if (p.CandidateStart != 0)
                {
                    var alias = Romaji.Katakana(p.Kana);
                    source = candidates.Contains(alias) ? alias : candidates[0];
                }
                var slot = new Slot(text.Length, source, candidates);
                // Names use the same short-text decision as speech. Keep the
                // IME's isolated homophones and unrelated verbs like しよう.
                if (!SpellingModel.NameGroup(slot) && (context == 0 || p.CandidateStart != 0 && context < 10))
                {
                    text.Append(p.Value);
                    continue;
                }
                slots.Add(slot);
                indices.Add(i);
                text.Append(source);
            }
            else text.Append(p.Value);
        }
        if (slots.Count == 0) return frame;
        var choices = model.Choose(text.ToString(), slots, cancellation);
        if (choices == null) return frame;
        var parts = frame.Parts.ToArray();
        bool ranked = false;
        for (int i = 0; i < indices.Count; i++)
        {
            // A close call stays editable with Space; it must not suppress
            // confident choices elsewhere in the same sentence.
            if (choices[i] is not [var pick]) continue;
            parts[indices[i]] = parts[indices[i]] with { Pick = pick + parts[indices[i]].CandidateStart };
            ranked = true;
        }
        return frame with { Parts = parts, Ranked = ranked };
    }

    public void Dispose()
    {
        queue.CompleteAdding();
        if (worker.Join(2000)) queue.Dispose();
        if (scorer.Join(2000)) scoring.Dispose();
        dictionary.Dispose();
    }
}
