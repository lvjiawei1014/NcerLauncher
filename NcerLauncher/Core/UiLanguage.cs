using System.Text.Json;
using System.Text.Json.Serialization;

namespace NcerLauncher.Core;

public static class UiLanguage
{
    public const string System = "system";
    public const string Chinese = "zh-CN";
    public const string English = "en-US";

    public static string Normalize(string? preference) =>
        preference is Chinese or English ? preference : System;

    public static string Resolve(string? preference, IEnumerable<string> windowsLanguages)
    {
        var saved = Normalize(preference);
        if (saved != System) return saved;
        foreach (string language in windowsLanguages)
        {
            if (Matches(language, "zh")) return Chinese;
            if (Matches(language, "en")) return English;
        }
        return English;
    }

    private static bool Matches(string language, string prefix) =>
        language.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
        language.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase);
}

internal sealed class UiLanguagePreferenceConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return UiLanguage.Normalize(reader.GetString());
        reader.Skip();
        return UiLanguage.System;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(UiLanguage.Normalize(value));
}
