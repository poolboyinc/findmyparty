using System.Globalization;
using System.Text;

namespace FindMyParty.Api.Common;

/// <summary>
/// A basic filter for user names and shown names: slurs and profanity in English and Serbian/Montenegrin
/// (Latin or Cyrillic, with or without accents, with digits standing in for letters). Not complete and not meant to be:
/// reports and bans catch the rest. Words that are also ordinary names or parts of them ("Dick", "Pedersen")
/// only count as whole words.
/// </summary>
public static class NameFilter
{
    /// <summary>Refused wherever they appear, even inside a longer name.</summary>
    private static readonly string[] Anywhere =
    [
        // English
        "nigger", "nigga", "faggot", "fagot", "retard", "cunt", "whore", "slut", "paedo", "pedophile", "paedophile",
        "hitler", "fuck", "shithead", "bullshit", "bitch", "asshole", "pussy", "porn", "wanker", "kkk",
        // Serbian / Montenegrin
        "picka", "pizda", "pizdu", "kurac", "kurca", "kurcu", "kurva", "kurve", "jebem", "jebi", "jebot", "jebac", "jeben", "jebo",
        "govno", "govna", "drolja", "siptar", "balija", "ustasa", "ustase", "kreten", "debil", "smrdljiv",
    ];

    /// <summary>Refused only as a word of their own.</summary>
    private static readonly HashSet<string> Words =
    [
        "fag", "fags", "dick", "cock", "spic", "kike", "chink", "twat", "nazi", "nazis", "sex", "anal", "cum", "tits", "shit", "rapist",
        "bastard", "peder", "pederu", "picko", "kurvo", "seks", "sise", "cigane", "ciganine",
    ];

    public static ApiException NotAllowed() =>
        ApiException.Invalid("That name is not allowed. Pick another one.", "name_not_allowed");

    /// <summary>True when the name is fine to show to others.</summary>
    public static bool IsAllowed(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        var words = Fold(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(Words.Contains)) return false;
        // Joined, so "f u c k" or "f_u_c_k" is caught as well.
        var joined = string.Concat(words);
        return !Anywhere.Any(bad => joined.Contains(bad, StringComparison.Ordinal));
    }

    /// <summary>Lower-case ASCII letters, with everything else turned into spaces: "Ј3b3m_ti" → "jebem ti".</summary>
    private static string Fold(string text)
    {
        var latin = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
            latin.Append(Cyrillic.TryGetValue(c, out var l) ? l : c switch
            {
                'đ' => "dj", 'ß' => "ss", 'ø' => "o", 'ł' => "l", 'æ' => "ae",
                '0' => "o", '1' => "i", '3' => "e", '4' => "a", '5' => "s", '7' => "t", '8' => "b", '@' => "a", '$' => "s", '!' => "i",
                _ => c.ToString()
            });

        var decomposed = latin.ToString().Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            folded.Append(c is >= 'a' and <= 'z' ? c : ' ');
        }
        return folded.ToString();
    }

    private static readonly Dictionary<char, string> Cyrillic = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['ђ'] = "dj", ['е'] = "e", ['ж'] = "z", ['з'] = "z",
        ['и'] = "i", ['ј'] = "j", ['к'] = "k", ['л'] = "l", ['љ'] = "lj", ['м'] = "m", ['н'] = "n", ['њ'] = "nj", ['о'] = "o",
        ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['ћ'] = "c", ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "c",
        ['ч'] = "c", ['џ'] = "dz", ['ш'] = "s", ['й'] = "j", ['ы'] = "y", ['э'] = "e", ['ю'] = "ju", ['я'] = "ja", ['ь'] = "",
        ['ъ'] = "", ['щ'] = "s", ['ё'] = "e",
    };
}
