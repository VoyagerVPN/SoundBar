// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF;
using System.Globalization;
using System.Windows;

namespace FluentFlyout.Classes;

public static class LocalizationManager
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    public static string LanguageCode { get; set; } = string.Empty;

    private static readonly Dictionary<string, string> _supportedLanguages = new()
    {
        { "System", "system" },
        { "English", "en-US" },
        { "Русский", "ru" },
    };

    public static Dictionary<string, string> SupportedLanguages => _supportedLanguages;

    public static void ApplyLocalization()
    {
        string culture = SettingsManager.Current.AppLanguage == "system"
            ? CultureInfo.CurrentUICulture.Name
            : SettingsManager.Current.AppLanguage;

        string languageCode = culture[..Math.Min(2, culture.Length)].ToLowerInvariant();
        LanguageCode = languageCode;

        var dictionaries = App.Current.Resources.MergedDictionaries;

        foreach (var dictionary in dictionaries.ToList())
        {
            if (dictionary.Source != null
                && dictionary.Source.OriginalString.StartsWith("Resources/Localization/", StringComparison.OrdinalIgnoreCase)
                && !dictionary.Source.OriginalString.EndsWith("Dictionary-en-US.xaml", StringComparison.OrdinalIgnoreCase))
            {
                dictionaries.Remove(dictionary);
            }
        }

        SettingsManager.Current.FlowDirection = FlowDirection.LeftToRight;
        SettingsManager.Current.FontFamily = "Segoe UI Variable, Segoe UI";

        Logger.Info("Applying localization for language: " + culture);

        if (languageCode == "en")
            return;

        if (languageCode == "ru")
        {
            try
            {
                var resourceDict = new ResourceDictionary
                {
                    Source = new Uri("Resources/Localization/Dictionary-ru.xaml", UriKind.Relative)
                };
                dictionaries.Add(resourceDict);
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to load Russian localization dictionary; falling back to en-US");
            }
        }
    }
}
