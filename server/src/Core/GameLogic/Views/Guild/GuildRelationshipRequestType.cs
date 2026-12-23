// <copyright file="GuildRelationshipRequestType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>What a guild wants to do with a relation to another one.</summary>
public enum GuildRelationshipRequestType
{
    /// <summary>It's not known.</summary>
    Undefined,

    /// <summary>To begin it.</summary>
    Join,

    /// <summary>To end it.</summary>
    Leave,

    /// <summary>To end the whole alliance. No client knows it.</summary>
    Disband,
}
