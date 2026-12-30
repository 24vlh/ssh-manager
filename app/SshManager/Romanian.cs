using System.IO;
using System.Text.Json;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>The words of the window in the second language. English stands in the source, see <see cref="Texts"/>, and Words/ro.json has each of these sentences in Romanian.</summary>
internal static class Romanian
{
    private const string Code = "ro";

    /// <summary>Give the library what this application speaks. It has to know that before it chooses a language.</summary>
    public static void Load()
    {
        using var file = typeof(Romanian).Assembly.GetManifestResourceStream("Romanian.json") ?? throw new InvalidOperationException("The Romanian words are missing.");
        using var words = JsonDocument.Parse(file);
        Lang.Add(Code, [.. words.RootElement.EnumerateObject().Select(one => KeyValuePair.Create(one.Name, one.Value.ValueKind == JsonValueKind.Array ? one.Value.EnumerateArray().Select(form => form.GetString()!).ToArray() : [one.Value.GetString()!]))]);
        // One word is enough to say that it speaks English too.
        Lang.Add("en", [KeyValuePair.Create<string, string[]>("SSH Manager", ["SSH Manager"])]);
        Texts.Elsewhere = (text, number, values) => Lang.Current != Code ? null : number is { } many ? Lang.Count(text, many, values!) : Lang.Say(text, values!);
    }
}
