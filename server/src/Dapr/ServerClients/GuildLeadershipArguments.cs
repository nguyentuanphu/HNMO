// <copyright file="GuildLeadershipArguments.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ServerClients;

/// <summary>
/// Arguments for passing a guild to another member.
/// </summary>
public record GuildLeadershipArguments(uint GuildId, string MasterName, string SuccessorName);
