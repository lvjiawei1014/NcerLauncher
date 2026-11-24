global using static NcerLauncher.Localization.AppStrings;

using System.Globalization;
using System.Collections.Concurrent;
using Microsoft.Windows.ApplicationModel.Resources;
using NcerLauncher.Core;

namespace NcerLauncher.Localization;

internal static class AppStrings
{
    private static readonly Lazy<ResourceManager> Manager = new(() =>
#if MSIX
        new ResourceManager()
#else
        new ResourceManager(Path.Combine(AppContext.BaseDirectory, "NcerLauncher.pri"))
#endif
    );
    private static readonly ConcurrentDictionary<string, string> Strings = new(StringComparer.Ordinal);

    internal static string Language { get; private set; } = UiLanguage.English;
    internal static string StartupPreference { get; private set; } = UiLanguage.System;

    internal static void Initialize(string preference)
    {
        StartupPreference = preference;
        Language = UiLanguage.Resolve(preference, Windows.System.UserProfile.GlobalizationPreferences.Languages);
    }

    internal static string T(string key) => Strings.GetOrAdd(key, ReadString);

    private static string ReadString(string key)
    {
        var manager = Manager.Value;
        var context = manager.CreateResourceContext();
        context.QualifierValues["Language"] = Language;
        var candidate = manager.MainResourceMap.TryGetValue("Resources/" + key, context);
        if (candidate is null && Language != UiLanguage.English)
        {
            context.QualifierValues["Language"] = UiLanguage.English;
            candidate = manager.MainResourceMap.TryGetValue("Resources/" + key, context);
        }
        if (candidate is null)
        {
            System.Diagnostics.Trace.TraceError("Missing localization resource: {0}", key);
            return key;
        }
        if (Language != UiLanguage.English &&
            (!candidate.QualifierValues.TryGetValue("Language", out var actual) ||
             !string.Equals(actual, Language, StringComparison.OrdinalIgnoreCase)))
            System.Diagnostics.Trace.TraceWarning("Localization fallback for {0}: {1}", Language, key);
        return candidate.ValueAsString;
    }

    internal static string TF(string key, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, T(key), values);

    internal static string TextError(string key, Exception error)
    {
        System.Diagnostics.Trace.TraceError("{0}: {1}", key, error);
        return T(key);
    }
}
