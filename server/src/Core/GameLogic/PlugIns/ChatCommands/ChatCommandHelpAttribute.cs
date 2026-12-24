// <copyright file="ChatCommandHelpAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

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
    /// <remarks>Unconfirmed: what is needed stands in &lt;&gt;, the rest in []. Possible values stand in the place of the name.</remarks>
    public string Usage => this.ArgumentsType is null
        ? this.Command
        : string.Join(' ', ChatCommandArguments.GetProperties(this.ArgumentsType).Where(x => x.Argument is not null).Select(Describe).Prepend(this.Command));

    private static string Describe(ChatCommandArgumentProperty property)
    {
        var name = property.ValidValues is { } values ? string.Join('|', values.ValidValues) : property.Argument!.ShortName;
        return property.Argument!.IsRequired ? $"<{name}>" : $"[{name}]";
    }
}
