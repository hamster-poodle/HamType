using System.Collections.Concurrent;
using System.Text;
using Windows.Data.Text;

namespace HamType;

internal enum PartKind { Fixed, Word, Phrase, Continuation, Manual }

public sealed record Part(string Kana, string[] Forms, int Pick, int CandidateStart = 0)
{
    internal PartKind Kind { get; init; }
    internal bool Selectable => Forms.Length > 1 || Kind is PartKind.Word or PartKind.Phrase;
    public string Value => Forms[Pick];
    public bool Rankable => Kind != PartKind.Manual && Forms.Length - CandidateStart > 1;
}

public sealed record Frame(string Kana, Part[] Parts, bool Ranked = false)
{
    public string Text => string.Concat(Parts.Select(p => p.Value));
    internal static Frame Literal(string kana) => new(kana, [new(kana, [kana], 0)]);
}

// Windows can return ordinary kanji while the model is loading or scoring an earlier sentence.
public sealed class Converter : IDisposable
{
    readonly BlockingCollection<Work> queue = new();
    readonly BlockingCollection<(Work Work, Frame Preview)> scoring = new();
    readonly Task<TextConversionGenerator?> dictionary = Task.Run(PrepareDictionary);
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

    // Keep WinRT initialization and enumeration off the UI thread and the IFELanguage STA.
    static async Task<TextConversionGenerator?> PrepareDictionary()
    {
        try
        {
            var generator = new TextConversionGenerator("ja-JP");
            if (generator.LanguageAvailableButNotInstalled) return null;
            await generator.GetCandidatesAsync("かな", 1);
            return generator;
        }
        catch (Exception) { return null; }
    }

    internal Task<string[]> Candidates(string kana, string display) => Task.Run(async () =>
    {
        string katakana = Romaji.Katakana(kana);
        List<string> forms = [display];
        try
        {
            if (await dictionary is { } generator)
                foreach (string value in await generator.GetCandidatesAsync(kana, 32))
                    if (value.Length > 0 && value != kana && value != katakana) forms.Add(value);
        }
        catch (Exception) { /* A missing dictionary must not prevent kana choices. */ }
        forms.Add(kana);
        forms.Add(katakana);
        return forms.Distinct(StringComparer.Ordinal).ToArray();
    });

    internal sealed class Work(string kana, Part[]? previous)
    {
        public readonly string Kana = kana;
        public readonly Part[]? Previous = previous;
        public volatile bool Cancelled;
        public volatile Frame? Preview;
        public readonly TaskCompletionSource<Frame> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    internal Work Schedule(string kana, Frame? previous = null)
    {
        Work work = new(kana, previous?.Parts.Any(p => p.Kind == PartKind.Manual) == true ? previous.Parts : null);
        if (kana.Length == 0) work.Result.SetResult(new("", []));
        else queue.Add(work);
        return work;
    }

    public Task<Frame> ConvertAsync(string kana) => Schedule(kana).Result.Task;

    Frame Convert(Japanese? japanese, Work work)
    {
        Part[] Automatic(string kana) => book.Match(japanese?.Convert(kana) ?? [new(kana, kana)]);
        var sentence = Automatic(work.Kana);
        if (work.Previous == null) return new(work.Kana, sentence);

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
            else parts.AddRange(Automatic(work.Kana[from..to]));
        }
        int start = 0, offset = 0;
        foreach (var part in work.Previous)
        {
            if (!work.Kana.AsSpan(offset).StartsWith(part.Kana, StringComparison.Ordinal)) break;
            if (part.Kind == PartKind.Manual)
            {
                Append(start, offset);
                parts.Add(part);
                start = offset + part.Kana.Length;
            }
            offset += part.Kana.Length;
        }
        Append(start, work.Kana.Length);
        return new(work.Kana, parts.ToArray());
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
        Japanese? japanese = null;
        try
        {
            try
            {
                japanese = new Japanese();
                japanese.Convert("かな");
                HasJapanese = true;
            }
            catch (Exception) { /* Keep the original kana on PCs without the Japanese language feature. */ }
            languageReady.SetResult(HasJapanese);
            foreach (var work in queue.GetConsumingEnumerable())
            {
                if (work.Cancelled) { work.Result.TrySetCanceled(); continue; }
                try
                {
                    book.Refresh();
                    var frame = Convert(japanese, work);
                    if (!work.Cancelled && frame.Parts.Any(p => p.Rankable) && UseContext())
                    {
                        work.Preview = frame;
                        scoring.Add((work, frame));
                    }
                    else work.Result.SetResult(frame);
                }
                catch (Exception) { work.Result.SetResult(Frame.Literal(work.Kana)); }
            }
        }
        finally
        {
            scoring.CompleteAdding();
            japanese?.Dispose();
        }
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
        foreach (var (work, preview) in scoring.GetConsumingEnumerable())
        {
            if (work.Cancelled) { work.Result.TrySetCanceled(); continue; }
            var result = preview;
            if (model != null)
            {
                try { result = Rank(model, preview); }
                catch (Exception) { /* Use the base conversion on any model error. */ }
            }
            work.Result.SetResult(result);
        }
    }

    static Frame Rank(SpellingModel model, Frame frame)
    {
        List<Slot> slots = [];
        List<int> indices = [];
        var text = new StringBuilder();
        for (int i = 0; i < frame.Parts.Length; i++)
        {
            var p = frame.Parts[i];
            if (p.Rankable)
            {
                // A typed reading may be registered even when Windows chose a different spelling.
                // Put a registered placeholder at the mask and keep the Windows result as the fallback.
                var candidates = p.CandidateStart == 0 ? p.Forms : p.Forms[p.CandidateStart..];
                string source = p.CandidateStart == 0 ? p.Value : candidates[0];
                slots.Add(new(text.Length, source, candidates));
                indices.Add(i);
                text.Append(source);
            }
            else text.Append(p.Value);
        }
        var choices = model.Choose(text.ToString(), slots);
        if (choices == null) return frame;
        var parts = frame.Parts.ToArray();
        for (int i = 0; i < indices.Count; i++)
            parts[indices[i]] = parts[indices[i]] with { Pick = choices[i] + parts[indices[i]].CandidateStart };
        return frame with { Parts = parts, Ranked = true };
    }

    public void Dispose()
    {
        queue.CompleteAdding();
        if (worker.Join(2000)) queue.Dispose();
        if (scorer.Join(2000)) scoring.Dispose();
    }
}
