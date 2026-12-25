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

        var requestedCulture = languages.FirstOrDefault(cu => string.Equals(cu.Name, arguments.IsoLanguageCode, StringComparison.OrdinalIgnoreCase))
                               ?? languages.FirstOrDefault(cu => cu.TwoLetterISOLanguageName == arguments.IsoLanguageCode
                                                                 || cu.ThreeLetterISOLanguageName == arguments.IsoLanguageCode);
        if (requestedCulture is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.RequestedLanguageNotFound), arguments.IsoLanguageCode).ConfigureAwait(false);
            await ShowAvailableLanguagesAsync(player, languages).ConfigureAwait(false);
        }
        else
        {
            player.Culture = requestedCulture;
            if (player.Account is { } account)
            {
                // The next login takes the language from the account.
                account.LanguageIsoCode = requestedCulture.TwoLetterISOLanguageName;
            }

            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LanguageChanged), requestedCulture.NativeName, requestedCulture.Name).ConfigureAwait(false);
        }
    }

    private static async ValueTask ShowAvailableLanguagesAsync(Player player, IEnumerable<CultureInfo> languages)
    {
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AvailableLanguagesCaption)).ConfigureAwait(false);
        foreach (var lang in languages.OrderBy(l => l.Name))
        {
            await player.ShowBlueMessageAsync($"  {lang.Name} - {lang.NativeName} / {lang.EnglishName}").ConfigureAwait(false);
        }
    }
}