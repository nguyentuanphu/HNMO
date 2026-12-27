// <copyright file="ChangeLanguageChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.PlugIns;

/// <summary>
/// A chat command plugin which handles the language change command.
/// </summary>
[Guid("06870B25-3240-49CF-ADD4-F3060EA1FA7D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ChangeLanguageChatCommandPlugIn_Name), Description = nameof(PlugInResources.ChangeLanguageChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ChangeLanguageChatCommandArgs), CharacterStatus.Normal)]
public class ChangeLanguageChatCommandPlugIn : ChatCommandPlugInBase<ChangeLanguageChatCommandArgs>
{
    private const string Command = "/language";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, ChangeLanguageChatCommandArgs arguments)
    {
        var languages = CultureHelper.GetAvailableCultures<PlayerMessage>();

        if (string.IsNullOrWhiteSpace(arguments.IsoLanguageCode))
        {
            await ShowAvailableLanguagesAsync(player, languages).ConfigureAwait(false);
            return;
        }

        var requestedCulture = await AccountLanguagePreferences.ApplyAsync(player, arguments.IsoLanguageCode).ConfigureAwait(false);
        if (requestedCulture is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.RequestedLanguageNotFound), arguments.IsoLanguageCode).ConfigureAwait(false);
            await ShowAvailableLanguagesAsync(player, languages).ConfigureAwait(false);
        }
        else
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LanguageChanged), requestedCulture.NativeName, requestedCulture.Name).ConfigureAwait(false);
        }
    }

    internal static string FormatLanguageLine(CultureInfo language, CultureInfo playerCulture)
    {
        var localized = LocalizedLanguageName(language, playerCulture);
        if (string.IsNullOrWhiteSpace(localized) || string.Equals(localized, language.NativeName, StringComparison.OrdinalIgnoreCase))
        {
            return $"  {language.Name} - {language.NativeName}";
        }

        return $"  {language.Name} - {language.NativeName} ({localized})";
    }

    private static async ValueTask ShowAvailableLanguagesAsync(Player player, IEnumerable<CultureInfo> languages)
    {
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AvailableLanguagesCaption)).ConfigureAwait(false);
        foreach (var lang in languages.OrderBy(l => l.Name))
        {
            await player.ShowBlueMessageAsync(FormatLanguageLine(lang, player.Culture)).ConfigureAwait(false);
        }
    }

    private static string? LocalizedLanguageName(CultureInfo language, CultureInfo playerCulture)
    {
        var target = language.Name.ToLowerInvariant();
        var viewer = playerCulture.TwoLetterISOLanguageName.ToLowerInvariant();
        return viewer switch
        {
            "en" => language.EnglishName,
            "vi" => target switch
            {
                "en" => "Tiếng Anh",
                "vi" => "Tiếng Việt",
                "de" => "Tiếng Đức",
                "pt" => "Tiếng Bồ Đào Nha",
                "zh-cn" or "zh" or "zh-hans" => "Tiếng Trung",
                _ => null,
            },
            "de" => target switch
            {
                "en" => "Englisch",
                "vi" => "Vietnamesisch",
                "de" => "Deutsch",
                "pt" => "Portugiesisch",
                "zh-cn" or "zh" or "zh-hans" => "Chinesisch",
                _ => null,
            },
            "pt" => target switch
            {
                "en" => "Inglês",
                "vi" => "Vietnamita",
                "de" => "Alemão",
                "pt" => "Português",
                "zh-cn" or "zh" or "zh-hans" => "Chinês",
                _ => null,
            },
            _ => null,
        };
    }
}