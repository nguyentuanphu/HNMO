// <copyright file="ChangeLanguageChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The new language.</summary>
public class ChangeLanguageChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the code of the language.</summary>
    [Argument("isoCode", false)]
    [ValueReference(ChatCommandValueReference.LanguageIsoCode)]
    public string? IsoCode { get; set; }
}
