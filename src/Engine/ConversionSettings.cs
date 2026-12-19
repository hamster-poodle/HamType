using System.Text.Json;
using Hamster.Spelling;

namespace HamType;

public sealed record ConversionSettings
{
    public bool UseContext { get; init; } = true;
    public static string Local => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HamType", "settings.json");
    internal static string PathFor(string dictionary) => Path.Combine(Path.GetDirectoryName(dictionary)!, "settings.json");

    public static ConversionSettings Read(string path)
    {
        try { return JsonSerializer.Deserialize<ConversionSettings>(File.ReadAllBytes(path)) ?? throw new JsonException(); }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
    }

    public void Save(string path) => CorrectionDictionary.WriteJson(path, this);
}
