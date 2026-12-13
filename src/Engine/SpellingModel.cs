using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace HamType;

internal record Slot(int Start, string Source, string[] Candidates);

// HamType owns its tokenizer, model session and scoring. The model returns vocabulary
// scores only; composing text and the allowed spellings remain under the editor's control.
internal sealed class SpellingModel : IDisposable
{
    const int Bos = 2, Mask = 4, Eos = 1;
    readonly InferenceSession session;
    readonly Dictionary<int, int> alphabet = [];
    readonly Dictionary<(int, int), (int Priority, int Token)> pairs = [];
    readonly int[] bytes, background;

    static SpellingModel()
    {
        // Disable the 1DS uploader before ORT initializes, and the Windows ETW provider via its API.
        Environment.SetEnvironmentVariable("ORT_DISABLE_TELEMETRY", "1");
        OrtEnv.Instance().DisableTelemetryEvents();
    }

    public SpellingModel(string directory)
    {
        using var reader = new BinaryReader(File.OpenRead(Path.Combine(directory, "mmbert.bpe")));
        if (reader.ReadInt32() != 0x31424D4B) throw new InvalidDataException("mmbert.bpe");
        background = new int[2048];
        bytes = new int[256];
        for (int i = 0; i < background.Length; i++) background[i] = reader.ReadInt32();
        for (int i = 0; i < bytes.Length; i++) bytes[i] = reader.ReadInt32();
        int characters = reader.ReadInt32();
        for (int i = 0; i < characters; i++) alphabet.Add(reader.ReadInt32(), reader.ReadInt32());
        int merges = reader.ReadInt32();
        for (int i = 0; i < merges; i++)
            pairs.Add((reader.ReadInt32(), reader.ReadInt32()), (i, reader.ReadInt32()));
        using SessionOptions options = new() { IntraOpNumThreads = Math.Min(Environment.ProcessorCount, 4) };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        session = new InferenceSession(Path.Combine(directory, "mmbert.onnx"), options);
    }

    public void Dispose() => session.Dispose();

    int[] Encode(string text)
    {
        List<int> tokens = [];
        foreach (string piece in text.Replace(' ', '▁').Split('▁').Select((v, i) => i == 0 ? v : "▁" + v))
        {
            int first = tokens.Count;
            foreach (var rune in piece.EnumerateRunes())
                if (alphabet.TryGetValue(rune.Value, out var token)) tokens.Add(token);
                else foreach (var b in Encoding.UTF8.GetBytes(rune.ToString())) tokens.Add(bytes[b]);

            while (tokens.Count > first + 1)
            {
                int best = int.MaxValue, at = -1, merged = 0;
                for (int i = first; i + 1 < tokens.Count; i++)
                    if (pairs.TryGetValue((tokens[i], tokens[i + 1]), out var pair) && pair.Priority < best)
                        (best, at, merged) = (pair.Priority, i, pair.Token);
                if (at < 0) break;
                tokens[at] = merged;
                tokens.RemoveAt(at + 1);
            }
        }
        return tokens.ToArray();
    }

    public int[]? Choose(string text, IReadOnlyList<Slot> slots)
    {
        if (slots.Count is < 1 or > 16 ||
            text.Count(char.IsLetterOrDigit) - slots.Sum(s => s.Source.Count(char.IsLetterOrDigit)) < 10) return null;
        var terms = slots.Select(s => s.Candidates.Select(t => Encode(
            (s.Start == 0 || text[s.Start - 1] == ' ' ? "▁" : "") + t)).ToArray()).ToArray();
        if (terms.SelectMany(t => t).Any(ids => ids.Length is 0 or > 32 || ids.Contains(3))) return null;
        var vocab = terms.SelectMany(group => group).SelectMany(t => t).ToHashSet();
        var rows = new List<int[]>();
        var positions = new List<(int Row, int Token)>();
        var lookup = new Dictionary<(int Slot, int Length), int>();
        bool normalize = terms.Any(group => group.Select(t => t.Length).Distinct().Count() > 1);

        string Before(int from, int end)
        {
            string part = text[from..end];
            if (from == 0 && !part.StartsWith(' ')) part = " " + part;
            return part.EndsWith(' ') ? part[..^1] : part;
        }
        // A single forward pass over a sentence covers all single-token homophones, even
        // two occurrences of the same reading. Each mask keeps its own output position.
        if (terms.All(group => group.All(ids => ids.Length == 1)))
        {
            List<int> row = [Bos];
            int cursor = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                row.AddRange(Encode(Before(cursor, slot.Start)));
                lookup[(i,1)] = positions.Count;
                positions.Add((0, row.Count));
                row.Add(Mask);
                cursor = slot.Start + slot.Source.Length;
            }
            row.AddRange(Encode(text[cursor..]));
            row.Add(Eos);
            rows.Add(row.ToArray());
        }
        else
        {
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                var prefix = Encode(Before(0, slot.Start));
                var suffix = Encode(text[(slot.Start + slot.Source.Length)..]);
                foreach (var length in terms[i].Select(t => t.Length).Distinct())
                {
                    if (rows.Count >= 24 || positions.Count + length > 128) return null;
                    lookup[(i,length)] = positions.Count;
                    for (int k = 0; k < length; k++) positions.Add((rows.Count, 1 + prefix.Length + k));
                    rows.Add([Bos, ..prefix, ..Enumerable.Repeat(Mask, length), ..suffix, Eos]);
                }
            }
        }

        int width = rows.Max(r => r.Length);
        if (width > 512 || width * rows.Count > 2048) return null;
        if (normalize)
        {
            vocab.UnionWith(background);
            vocab.UnionWith(rows.SelectMany(r => r));
        }
        var columns = vocab.Order().Index().ToDictionary(item => item.Item, item => item.Index);
        DenseTensor<long> ids = new([rows.Count, width]), attention = new([rows.Count, width]);
        for (int r = 0; r < rows.Count; r++)
            for (int c = 0; c < rows[r].Length; c++)
            {
                ids[r,c] = rows[r][c];
                attention[r,c] = 1;
            }
        static NamedOnnxValue Vector(string name, IEnumerable<int> values)
        {
            var array = values.Select(v => (long)v).ToArray();
            return NamedOnnxValue.CreateFromTensor(name, new DenseTensor<long>(array, [array.Length]));
        }
        using var output = session.Run(new[] {
            NamedOnnxValue.CreateFromTensor("input_ids", ids),
            NamedOnnxValue.CreateFromTensor("attention_mask", attention),
            Vector("positions", positions.Select(p => p.Row * width + p.Token)),
            Vector("vocab_ids", columns.Keys)
        });
        var logits = output.First().AsTensor<float>().ToArray();
        if (normalize)
        {
            for (int p = 0; p < positions.Count; p++)
            {
                var row = logits.AsSpan(p * vocab.Count, vocab.Count);
                float peak = float.NegativeInfinity;
                foreach (float f in row) peak = Math.Max(f, peak);
                double sum = 0;
                foreach (float f in row) sum += Math.Exp(f - peak);
                float z = peak + (float)Math.Log(sum);
                for (int j = 0; j < row.Length; j++) row[j] -= z;
            }
        }
        int[] picks = new int[slots.Count];
        for (int i = 0; i < terms.Length; i++)
        {
            double Score(int[] word)
            {
                int first = lookup[(i, word.Length)];
                return word.Select((id, j) => (double)logits[(first + j) * vocab.Count + columns[id]]).Average();
            }
            var leaders = terms[i].Select(Score).Index().OrderByDescending(t => t.Item).Take(2).ToArray();
            if (!(leaders[0].Item - leaders[1].Item >= 3)) return null;
            picks[i] = leaders[0].Index;
        }
        return picks;
    }
}
