// <copyright file="PlayerMessageExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>
/// Extensions to show (localized) messages to a <see cref="Player"/>.
/// </summary>
public static class PlayerMessageExtensions
{
    /// <summary>
    /// Gets the localized message.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="resourceName">Name of the resource.</param>
    /// <param name="formatArguments">The format arguments.</param>
    /// <returns>The localized message.</returns>
    public static string GetLocalizedMessage(this Player player, string resourceName, params ReadOnlySpan<object?> formatArguments)
    {
        var template = PlayerMessage.ResourceManager.GetString(resourceName, player.Culture);
        return FormatLocalizedTemplate(template, player.Culture, formatArguments);
    }

    internal static string FormatLocalizedTemplate(string? template, System.Globalization.CultureInfo culture, params ReadOnlySpan<object?> formatArguments)
    {
        var text = template ?? string.Empty;
        if (formatArguments.Length == 0)
        {
            return text;
        }

        var hasLocalized = false;
        foreach (var arg in formatArguments)
        {
            if (arg is LocalizedString)
            {
                hasLocalized = true;
                break;
            }
        }

        if (!hasLocalized)
        {
            return string.Format(text, formatArguments);
        }

        var resolved = new object?[formatArguments.Length];
        for (int i = 0; i < formatArguments.Length; i++)
        {
            resolved[i] = formatArguments[i] is LocalizedString localized
                ? localized.GetTranslation(culture) ?? string.Empty
                : formatArguments[i];
        }

        return string.Format(text, resolved);
    }

    /// <summary>
    /// Easier way to show a localized blue message to the player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="messageKey">The message resource key.</param>
    /// <param name="arguments">The parameters for the message.</param>
    public static ValueTask ShowLocalizedBlueMessageAsync(this Player player, string messageKey, params ReadOnlySpan<object?> arguments)
    {
        var message = player.GetLocalizedMessage(messageKey, arguments);
        return player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(message, MessageType.BlueNormal));
    }

    /// <summary>
    /// Easier way to show a localized golden message to the player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="messageKey">The message resource key.</param>
    /// <param name="arguments">The parameters for the message.</param>
    public static ValueTask ShowLocalizedGoldenMessageAsync(this Player player, string messageKey, params ReadOnlySpan<object?> arguments)
    {
        var message = player.GetLocalizedMessage(messageKey, arguments);
        return player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(message, MessageType.GoldenCenter));
    }

    /// <summary>
    /// Easier way to show a blue message to the player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="message">The message.</param>
    public static ValueTask ShowBlueMessageAsync(this Player player, string message)
    {
        return player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(message, MessageType.BlueNormal));
    }
}
