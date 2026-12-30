global using static SshManager.Window.Texts;
using System.Globalization;

namespace SshManager.Window;

/// <summary>
/// Every sentence that a person reads. The English text is its own key, so the source says what the screen says, and Words/ro.json has the same text in Romanian.
/// The places in a sentence are numbered, because another language puts them in another order.
/// </summary>
public static class Texts
{
    /// <summary>The sentence in the language of the person, or null while that is English. The number is there for a sentence that counts something.</summary>
    public static Func<string, long?, object?[], string?> Elsewhere { get; set; } = (_, _, _) => null;

    /// <summary>A sentence. What stands behind a "|" only tells two equal English texts apart and is never shown.</summary>
    public static string T(string text, params object?[] values) => Elsewhere(text, null, values) ?? Fill(text, values);

    /// <summary>A sentence that counts something. The number is {0}, everything else begins with {1}. The text for several is the key.</summary>
    public static string Count(string one, string many, long number, params object?[] values) => Elsewhere(many, number, values) ?? Fill(number == 1 ? one : many, [number, .. values]);

    private static string Fill(string text, object?[] values)
    {
        if (text.IndexOf('|', StringComparison.Ordinal) is > 0 and var end) text = text[..end];
        return values.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, values);
    }
}
