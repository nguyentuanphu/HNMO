// <copyright file="DiscordSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Views;

/// <summary>A stand-in for the settings of Discord: nothing is mirrored.</summary>
public sealed class DiscordSettings : IDiscordSettings
{
    /// <summary>Gets the only instance.</summary>
    public static DiscordSettings Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<DiscordIntegrationInfo> GetInfoAsync(Player player) => new(new DiscordIntegrationInfo());
}
