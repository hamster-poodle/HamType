using System.Text.Json;

namespace HamType;

public sealed record ConversionSettings
{
    public bool UseContext { get; init; } = true;
    public static string Local => PathFor(WordBook.Local);
    internal static string PathFor(string dictionary) => Path.Combine(Path.GetDirectoryName(dictionary)!, "settings.json");

    public static ConversionSettings Read(string path)
    {
        try { return JsonSerializer.Deserialize<ConversionSettings>(File.ReadAllBytes(path)) ?? throw new JsonException(); }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
    }

    public void Save(string path) => WordBook.WriteJson(path, this);
}
