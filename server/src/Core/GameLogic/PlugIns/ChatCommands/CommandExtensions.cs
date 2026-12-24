// <copyright file="CommandExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.GameLogic.Properties;

/// <summary>Reads the values behind a command.</summary>
/// <remarks>
/// Values are separated by spaces and come in the order of the properties. A command with a <c>=</c> in it uses only values which are written
/// as <c>name=value</c>. A wrong value stops the command.
/// </remarks>
public static class CommandExtensions
{
    /// <summary>Reads the values of a command.</summary>
    /// <param name="arguments">Gets the values. If something is wrong, only some of them.</param>
    /// <param name="command">The whole command.</param>
    /// <returns>Makes the text which says what is wrong; <c>null</c> if nothing is.</returns>
    public static Func<string>? Read(this ArgumentsBase arguments, string command)
    {
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1..];
        var open = ChatCommandArguments.GetProperties(arguments.GetType()).Where(x => x.Argument is not null).ToList();
        var needed = open.Count(x => x.Argument!.IsRequired);
        var isNamed = words.Any(x => x.Contains('='));
        if (!isNamed && words.Length < needed)
        {
            return () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.CommandExtensionsInvalidArgumentCount, needed, words.Length);
        }

        var found = new List<(ChatCommandArgumentProperty Property, string Text)>();
        var others = new Queue<string>();
        foreach (var word in words)
        {
            var end = word.IndexOf('=');
            if (!isNamed)
            {
                others.Enqueue(word);
            }
            else if (end > 0 && open.Find(x => x.Argument!.ShortName.Equals(word[..end], StringComparison.OrdinalIgnoreCase)) is { } named)
            {
                open.Remove(named);
                found.Add((named, word[(end + 1)..]));
            }
        }

        while (open.Count > 0 && others.TryDequeue(out var word))
        {
            found.Add((open[0], word));
            open.RemoveAt(0);
        }

        if (open.Find(x => x.Argument!.IsRequired) is { } missing)
        {
            return () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.CommandExtensions_RequiredArgumentMissing, missing.DisplayName);
        }

        foreach (var (property, text) in found)
        {
            if (!TryConvert(property, text, out var value))
            {
                return () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.CommandExtensionsArgumentInvalidType, property.DisplayName, Describe(property));
            }

            property.SetValue(arguments, value);
        }

        return null;
    }

    private static bool TryConvert(ChatCommandArgumentProperty property, string text, out object? value)
    {
        value = null;
        if (property.ValidValues is { } valid)
        {
            if (valid.ValidValues.FirstOrDefault(x => x.Equals(text, StringComparison.OrdinalIgnoreCase)) is not { } known)
            {
                return false;
            }

            text = known;
        }

        var type = GetValueType(property);
        if (type == typeof(bool))
        {
            value = text switch
            {
                "1" => true,
                "0" => false,
                _ => bool.TryParse(text, out var parsed) ? parsed : null,
            };
        }
        else
        {
            try
            {
                value = Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
            }
            catch (Exception exception) when (exception is FormatException or OverflowException)
            {
                return false;
            }
        }

        return value is not null && property.Range?.IsValid(value) is not false;
    }

    private static string Describe(ChatCommandArgumentProperty property)
        => property.ValidValues is { } values ? string.Join('|', values.ValidValues)
            : property.Range is { } range ? string.Create(CultureInfo.InvariantCulture, $"{range.Minimum}-{range.Maximum}")
            : GetValueType(property).Name;

    private static Type GetValueType(ChatCommandArgumentProperty property) => Nullable.GetUnderlyingType(property.Type) ?? property.Type;
}
