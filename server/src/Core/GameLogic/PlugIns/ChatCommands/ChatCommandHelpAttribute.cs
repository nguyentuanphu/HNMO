// <copyright file="ChatCommandHelpAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;

/// <summary>Describes a command for players.</summary>
/// <param name="command">The command, with its slash.</param>
/// <param name="argumentsType">The type of the values behind it, if it takes any.</param>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ChatCommandHelpAttribute(string command, Type? argumentsType = null) : Attribute
{
    /// <summary>Gets the command.</summary>
    public string Command { get; } = command;

    /// <summary>Gets the type of the values.</summary>
    public Type? ArgumentsType { get; } = argumentsType;

    /// <summary>Gets how the command is written.</summary>
    /// <remarks>Each value stands in braces, with what is possible: the allowed values, the kind of reference or the range, if it has an upper end.</remarks>
    public string Usage => this.ArgumentsType is null
        ? this.Command
        : string.Join(' ', ChatCommandArguments.GetProperties(this.ArgumentsType).Where(x => x.Argument is not null).Select(Describe).Prepend(this.Command));

    private static string Describe(ChatCommandArgumentProperty property)
    {
        var possible = property.ValidValues is { } values ? string.Join('|', values.ValidValues)
            : property.ValueReference is { Kind: not ChatCommandValueReference.None } reference ? reference.Kind.ToString()
            : property.Range is { Maximum: not int.MaxValue } range ? string.Create(CultureInfo.InvariantCulture, $"{range.Minimum}-{range.Maximum}")
            : null;
        return possible is null ? $"{{{property.DisplayName}}}" : $"{{{property.DisplayName}: {possible}}}";
    }
}
