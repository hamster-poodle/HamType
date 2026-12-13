using System.Runtime.InteropServices;

namespace HamType;

internal readonly record struct Morph(string Reading, string Value, bool StartsPhrase = true, bool IsNoun = false);

// Windows SDK msime.h. IFELanguage lives on the converter STA, never in the application being typed into.
internal sealed class Japanese : IDisposable
{
    [ComImport, Guid("019F7152-E6DB-11D0-83C3-00C04FDDB82E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFELanguage
    {
        void Open();
        void Close();
        [PreserveSig] int GetJMorphResult(uint request, uint mode, int length,
            [MarshalAs(UnmanagedType.LPWStr)] string text, IntPtr info, out IntPtr result);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Result
    {
        public uint Size;
        public IntPtr Output;
        public ushort Length;
        public IntPtr Reading;
        public ushort ReadingLength;
        public IntPtr InputPos, OutputIndex, ReadingIndex, MonoRuby, Words;
        public int Count;
        public IntPtr Private;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Word
    {
        public ushort DisplayStart, ReadStart, DisplayLength, ReadLength;
        public uint Reserved;
        public ushort Pos, Flags;
        public IntPtr Info;
    }

    readonly IFELanguage language;

    public Japanese()
    {
        language = (IFELanguage)Activator.CreateInstance(Type.GetTypeFromProgID("MSIME.Japan", true)!)!;
        language.Open();
    }

    public void Dispose()
    {
        try { language.Close(); }
        finally { Marshal.FinalReleaseComObject(language); }
    }

    public List<Morph> Convert(string kana)
    {
        var tokens = new List<Morph>();
        int begin = 0;
        while (begin < kana.Length)
        {
            if (!JapaneseChar(kana[begin]))
            {
                string literal = kana[begin++].ToString();
                tokens.Add(new(literal, literal));
                continue;
            }
            int end = begin + 1;
            while (end < kana.Length && end - begin < 72 && JapaneseChar(kana[end])) end++;
            string part = kana[begin..end];
            if (part.Length == 1 || !TryPhrase(part, tokens))
                tokens.Add(new(part, part));
            begin = end;
        }
        return tokens;

        static bool JapaneseChar(char c) => c is >= 'ぁ' and <= 'ゖ' or 'ー' or '、' or 'ヵ' or 'ヶ';
    }

    bool TryPhrase(string text, List<Morph> destination)
    {
        const uint convert = 0x10000, multipleClauses = 0x02000000, bestFirst = 0x4000;
        int hr = language.GetJMorphResult(convert, multipleClauses | bestFirst,
            text.Length, text, IntPtr.Zero, out var memory);
        if (memory == IntPtr.Zero) return false;
        try
        {
            if (hr != 0) return false;
            var result = Marshal.PtrToStructure<Result>(memory);
            if (result.Length == 0 || result.Output == 0 || result.Words == 0 ||
                result.Count <= 0 || result.Count > text.Length) return false;
            string value = Marshal.PtrToStringUni(result.Output, result.Length);
            List<Morph> words = new(result.Count);
            int read = 0, written = 0;
            for (int i = 0; i < result.Count; i++)
            {
                var w = Marshal.PtrToStructure<Word>(result.Words + i * Marshal.SizeOf<Word>());
                if (w.ReadStart != read || w.DisplayStart != written || w.ReadLength == 0 ||
                    read + w.ReadLength > text.Length || written + w.DisplayLength > value.Length) return false;
                // WDD.fPhrase joins inflections (青 + い). Nouns (msime.h,
                // JPOS_MEISHI_FUTSU .. JPOS_KAZU_SUSHI) can be looked up alone,
                // leaving honorifics and particles such as さんと untouched.
                words.Add(new(text.Substring(read, w.ReadLength), value.Substring(written, w.DisplayLength),
                    i == 0 || (w.Flags & 1) != 0, w.Pos is >= 100 and <= 128));
                read += w.ReadLength;
                written += w.DisplayLength;
            }
            if (read != text.Length || written != value.Length) return false;
            destination.AddRange(words);
            return true;
        }
        finally { Marshal.FreeCoTaskMem(memory); }
    }
}
