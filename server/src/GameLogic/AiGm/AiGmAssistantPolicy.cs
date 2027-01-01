// <copyright file="AiGmAssistantPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AiGm;

/// <summary>
/// Fail-closed policy controlling whether the AI GM Assistant is active.
/// Both the Hub feature switch (<see cref="HubSwitchId"/>) and the host toggle
/// (<see cref="HostEnabled"/>) default to <see langword="false"/> and must both be
/// <see langword="true"/> for <see cref="EffectiveEnabled"/> to be <see langword="true"/>.
/// </summary>
public sealed record AiGmAssistantPolicy
{
    /// <summary>
    /// Canonical Hub switch identifier for the AI GM Assistant.
    /// </summary>
    public const string HubSwitchId = HNMO.Integrity.HostFeatureKeys.Assistant;

    /// <summary>
    /// Default Hub switch state string (fail-closed off).
    /// </summary>
    public const string DefaultState = "off";

    /// <summary>
    /// Gets the default fail-closed policy instance (all switches off).
    /// </summary>
    public static AiGmAssistantPolicy Default { get; } = new();

    /// <summary>
    /// Gets the Hub switch identifier.
    /// </summary>
    public string SwitchId { get; init; } = HubSwitchId;

    /// <summary>
    /// Gets the default Hub switch state string.
    /// </summary>
    public string DefaultSwitchState { get; init; } = DefaultState;

    /// <summary>
    /// Gets a value indicating whether the Hub feature switch is enabled. Defaults to <see langword="false"/>.
    /// </summary>
    public bool HubEnabled { get; init; }

    /// <summary>
    /// Gets a value indicating whether Classic worlds enable this feature by default. Defaults to <see langword="false"/>.
    /// </summary>
    public bool ClassicDefaultEnabled { get; init; }

    /// <summary>
    /// Gets a value indicating whether the server host has enabled the AI GM Assistant. Defaults to <see langword="false"/>.
    /// </summary>
    public bool HostEnabled { get; init; }

    /// <summary>
    /// Gets a value indicating whether the AI GM Assistant is effectively enabled (fail-closed).
    /// </summary>
    public bool EffectiveEnabled =>
        this.HubEnabled
        && this.HostEnabled
        && HNMO.GameLogic.HostFeatureSource.IsAllowed(HNMO.Integrity.HostFeatureKeys.Assistant);

    /// <summary>
    /// Creates an <see cref="AiGmAssistantPolicy"/> with explicit switch states (all defaulting to <see langword="false"/>).
    /// </summary>
    /// <param name="hubEnabled">Whether the Hub switch is enabled.</param>
    /// <param name="hostEnabled">Whether the host toggle is enabled.</param>
    /// <param name="classicDefaultEnabled">Whether Classic default is enabled.</param>
    /// <returns>A configured <see cref="AiGmAssistantPolicy"/>.</returns>
    public static AiGmAssistantPolicy Create(
        bool hubEnabled = false,
        bool hostEnabled = false,
        bool classicDefaultEnabled = false) => new()
        {
            HubEnabled = hubEnabled,
            HostEnabled = hostEnabled,
            ClassicDefaultEnabled = classicDefaultEnabled,
        };
}
