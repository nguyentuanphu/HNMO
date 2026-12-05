// <copyright file="TimeSpanUnit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Globalization;

/// <summary>
/// A unit in which <see cref="TimeSpanField"/> shows a duration (owner decision 6 Dec 2026: settings show minutes or
/// seconds, not milliseconds). Only the display changes; the stored <see cref="TimeSpan"/> is the same.
/// </summary>
/// <param name="Id">The id of the unit, used as option value.</param>
/// <param name="Length">The length of one unit.</param>
/// <param name="NameEn">The English name.</param>
/// <param name="NameVi">The Vietnamese name.</param>
public sealed record TimeSpanUnit(string Id, TimeSpan Length, string NameEn, string NameVi)
{
    /// <summary>Gets the units, largest first.</summary>
    public static IReadOnlyList<TimeSpanUnit> All { get; } =
    [
        new("d", TimeSpan.FromDays(1), "days", "ngày"),
        new("h", TimeSpan.FromHours(1), "hours", "giờ"),
        new("min", TimeSpan.FromMinutes(1), "minutes", "phút"),
        new("s", TimeSpan.FromSeconds(1), "seconds", "giây"),
        new("ms", TimeSpan.FromMilliseconds(1), "milliseconds", "mili giây"),
    ];

    /// <summary>Gets the name in the current UI language.</summary>
    public string Name => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? this.NameVi : this.NameEn;

    /// <summary>
    /// The largest unit that shows the value as a whole number (1 hour as "1 hours", 90 seconds as "90 seconds",
    /// 1.5 seconds as "1500 milliseconds"); zero shows in seconds.
    /// </summary>
    /// <param name="value">The duration.</param>
    /// <returns>The unit to show it in.</returns>
    public static TimeSpanUnit BestFor(TimeSpan value)
    {
        if (value == TimeSpan.Zero)
        {
            return ById("s");
        }

        foreach (var unit in All)
        {
            if (value.Ticks % unit.Length.Ticks == 0)
            {
                return unit;
            }
        }

        return ById("ms");
    }

    /// <summary>Finds a unit by its id; unknown ids give seconds.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The unit.</returns>
    public static TimeSpanUnit ById(string? id) => All.FirstOrDefault(u => u.Id == id) ?? All.First(u => u.Id == "s");

    /// <summary>The value as a number of this unit, as shown in the field (invariant, up to 3 decimals).</summary>
    /// <param name="value">The duration.</param>
    /// <returns>The number text.</returns>
    public string Format(TimeSpan value) =>
        ((decimal)value.Ticks / this.Length.Ticks).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Reads a number of this unit (a comma is taken as decimal point).</summary>
    /// <param name="text">The number text.</param>
    /// <param name="value">The duration.</param>
    /// <returns><c>true</c> if the text is a number of at least 0.</returns>
    public bool TryParse(string? text, out TimeSpan value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)
            || !decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            || amount < 0)
        {
            return false;
        }

        try
        {
            value = TimeSpan.FromTicks((long)Math.Round(amount * this.Length.Ticks));
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}
