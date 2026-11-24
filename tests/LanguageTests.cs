using NcerLauncher.Core;

internal static class LanguageTests
{
    public static void Run(Action<bool, string> check)
    {
        check(UiLanguage.Resolve(null, ["fr-FR", "zh-TW", "en-GB"]) == UiLanguage.Chinese,
            "The first supported Windows language wins");
        check(UiLanguage.Resolve("system", ["EN-GB", "zh-CN"]) == UiLanguage.English,
            "English variants map to en-US in preference order");
        check(UiLanguage.Resolve("zh-CN", ["en-US"]) == UiLanguage.Chinese,
            "An explicit app language overrides Windows");
        check(UiLanguage.Resolve("invalid", ["fr-FR"]) == UiLanguage.English,
            "Invalid preferences follow Windows with English fallback");

        var directory = Directory.CreateTempSubdirectory("ncer-language").FullName;
        try
        {
            var file = Path.Combine(directory, "settings.json");
            File.WriteAllText(file, """{"Version":3,"IconSize":72}""");
            var store = new StateStore(directory);
            check(StateStore.ReadLanguagePreference(directory) == "system" && store.Load().IconSize == 72,
                "Existing layouts without a language follow Windows");
            File.WriteAllText(file, """{"Version":3,"IconSize":80,"UiLanguage":42}""");
            check(StateStore.ReadLanguagePreference(directory) == "system" && store.Load().IconSize == 80,
                "An invalid language field does not discard the rest of the layout");

            var state = store.Load();
            state.UiLanguage = UiLanguage.Chinese;
            store.Save(state);
            store.Save(state);
            check(new StateStore(directory).Load().UiLanguage == UiLanguage.Chinese,
                "An explicit language survives a settings reload");
            File.WriteAllText(file, "{");
            check(StateStore.ReadLanguagePreference(directory) == UiLanguage.Chinese && !File.Exists(file + ".damaged"),
                "Startup reads the backup language without modifying settings");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
