// <copyright file="PlayerMessageExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Globalization;
using HNMO.GameLogic;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Tells a player why a packet has no effect.</summary>
internal static class PlayerMessageExtensions
{
    /// <summary>Shows a blue message.</summary>
    /// <param name="player">The player.</param>
    /// <param name="text">The text.</param>
    /// <returns>The task.</returns>
    public static ValueTask ShowBlueMessageAsync(this Player player, string text)
        => player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal));

    /// <summary>Shows a blue message in the language of the server.</summary>
    /// <param name="player">The player.</param>
    /// <param name="english">The English text.</param>
    /// <param name="vietnamese">The Vietnamese text.</param>
    /// <returns>The task.</returns>
    public static ValueTask ShowBlueMessageAsync(this Player player, string english, string vietnamese)
        => player.ShowBlueMessageAsync((PlayerMessage.Culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "vi" ? vietnamese : english);
}
