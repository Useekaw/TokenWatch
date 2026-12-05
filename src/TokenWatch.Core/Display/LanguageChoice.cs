using System.Globalization;

namespace TokenWatch.Core.Display;

// The language in the settings. System follows the display language of Windows: German for any German culture, English otherwise.
public enum LanguageChoice
{
    System,
    German,
    English,
}

public static class LanguageChoices
{
    public static Language Resolve(this LanguageChoice choice, CultureInfo culture) => choice switch
    {
        LanguageChoice.German => Language.German,
        LanguageChoice.English => Language.English,
        _ => culture.TwoLetterISOLanguageName == "de" ? Language.German : Language.English,
    };
}
