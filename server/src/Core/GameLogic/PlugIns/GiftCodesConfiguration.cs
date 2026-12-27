// <copyright file="GiftCodesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="GiftCodesPlugIn"/>.</summary>
public class GiftCodesConfiguration
{
    /// <summary>Gets or sets the time zone identifier for code schedules and logs.</summary>
    public string TimeZone { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets the maximum invalid attempts allowed inside <see cref="WrongTriesWindowMinutes"/>.</summary>
    public int WrongTriesLimit { get; set; } = 5;

    /// <summary>Gets or sets the rate-limit window duration in minutes after too many wrong codes.</summary>
    public int WrongTriesWindowMinutes { get; set; } = 60;

    /// <summary>Gets or sets a value indicating whether website redemption is permitted.</summary>
    public bool AllowWebsite { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether public gift codes are shown in the client list.</summary>
    public bool ShowPublicCodes { get; set; } = true;

    /// <summary>Gets or sets the maximum number of claim log entries retained.</summary>
    public int LogKept { get; set; } = 5000;

    /// <summary>Gets or sets the state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "../save/gift-codes.json";
}
