// <copyright file="HostLoginClaim.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Globalization;
using System.Text.Json;

/// <summary>The day thresholds of the host sign-in renewal, counted from the host's last sign-in.</summary>
/// <param name="Early">The early reminder.</param>
/// <param name="Remind">The reminder for the host and the game masters.</param>
/// <param name="Restrict">No new accounts or characters, one game realm.</param>
/// <param name="Lock">The next start waits for the host's sign-in.</param>
public sealed record HostLoginDays(int Early, int Remind, int Restrict, int Lock)
{
    /// <summary>The smallest number of days before the first step and between two steps.</summary>
    public const int MinimumStep = 7;

    /// <summary>The largest accepted threshold.</summary>
    public const int Maximum = 3650;

    /// <summary>Gets the thresholds the Hub starts with.</summary>
    public static HostLoginDays Default { get; } = new(23, 30, 44, 51);

    /// <summary>Gets a value indicating whether every step keeps the safe minimum.</summary>
    public bool IsSafe =>
        this.Early >= MinimumStep
        && this.Lock <= Maximum
        && (long)this.Remind - this.Early >= MinimumStep
        && (long)this.Restrict - this.Remind >= MinimumStep
        && (long)this.Lock - this.Restrict >= MinimumStep;
}

/// <summary>
/// The Hub's signed setting of the host sign-in renewal (the optional <c>hostLogin</c> claim of the feature policy).
/// The Hub sends it only while the renewal is switched on.
/// </summary>
/// <param name="Enabled">Whether the renewal is switched on.</param>
/// <param name="Exempt">Whether this host is exempt.</param>
/// <param name="Paid">Whether this host has a paid plan, which the licence rules cover instead.</param>
/// <param name="CountFrom">The moment the count starts.</param>
/// <param name="SignedInAt">The last sign-in the Hub knows, if any.</param>
/// <param name="Days">The thresholds.</param>
public sealed record HostLoginClaim(
    bool Enabled,
    bool Exempt,
    bool Paid,
    DateTimeOffset CountFrom,
    DateTimeOffset? SignedInAt,
    HostLoginDays Days)
{
    /// <summary>The claim's name in the signed payload.</summary>
    public const string PropertyName = "hostLogin";

    /// <summary>
    /// Reads the claim. Anything missing, malformed or below the safe minimums gives <see langword="null"/>, which
    /// means "no renewal rule": a bad setting never restricts a host and never makes the rest of the policy invalid.
    /// </summary>
    /// <param name="root">The signed payload.</param>
    /// <returns>The claim, or <see langword="null"/>.</returns>
    public static HostLoginClaim? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(PropertyName, out var claim)
            || claim.ValueKind != JsonValueKind.Object
            || !TryBool(claim, "enabled", out var enabled)
            || !TryBool(claim, "exempt", out var exempt)
            || !TryBool(claim, "paid", out var paid)
            || !TryTime(claim, "countFrom", out var countFrom)
            || !claim.TryGetProperty("days", out var daysElement)
            || daysElement.ValueKind != JsonValueKind.Object
            || !TryDay(daysElement, "early", out var early)
            || !TryDay(daysElement, "remind", out var remind)
            || !TryDay(daysElement, "restrict", out var restrict)
            || !TryDay(daysElement, "lock", out var lockDay))
        {
            return null;
        }

        var days = new HostLoginDays(early, remind, restrict, lockDay);
        return days.IsSafe
            ? new HostLoginClaim(enabled, exempt, paid, countFrom, TryTime(claim, "signedInAt", out var signedIn) ? signedIn : null, days)
            : null;
    }

    private static bool TryBool(JsonElement element, string name, out bool value)
    {
        value = false;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return false;
        }

        value = property.GetBoolean();
        return true;
    }

    private static bool TryDay(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetInt32(out value);
    }

    private static bool TryTime(JsonElement element, string name, out DateTimeOffset value)
    {
        value = default;
        return element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(property.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);
    }
}
