// <copyright file="ChangeLanguageChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Changes the language of the texts.</summary>
/// <remarks>Unconfirmed: without a code, and after a wrong one, the languages are listed.</remarks>
[Guid("06870B25-3240-49CF-ADD4-F3060EA1FA7D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ChangeLanguageChatCommandPlugIn_Name), Description = nameof(PlugInResources.ChangeLanguageChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ChangeLanguageChatCommandArgs))]
public class ChangeLanguageChatCommandPlugIn : ChatCommandPlugInBase<ChangeLanguageChatCommandArgs>
{
    private const string Command = "/language";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, ChangeLanguageChatCommandArgs arguments)
    {
        if (arguments.IsoCode is not { } code)
        {
            ShowLanguages(player);
        }
        else if (player.TrySetLanguage(code) is { } language)
        {
            Show(player, () => PlayerMessage.LanguageChanged, language.NativeName, language.TwoLetterISOLanguageName);
        }
        else
        {
            Show(player, () => PlayerMessage.RequestedLanguageNotFound, code);
            ShowLanguages(player);
        }

        return default;
    }

    private static void ShowLanguages(Player player)
    {
        player.ShowMessage(() => PlayerMessage.AvailableLanguagesCaption);
        foreach (var language in PlayerLanguage.Supported)
        {
            player.ShowMessage(() => $"{language.TwoLetterISOLanguageName}: {language.NativeName}");
        }
    }
}
