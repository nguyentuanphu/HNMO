// <copyright file="CastleSiegeStateScheduleEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Properties;

/// <summary>
/// An entry in the schedule of the castle siege.
/// </summary>
[Cloneable]
public partial class CastleSiegeStateScheduleEntry
{
    /// <summary>Gets or sets the state.</summary>
    public CastleSiegeState State { get; set; }

    /// <summary>Gets or sets the day of the week.</summary>
    public DayOfWeek DayOfWeek { get; set; }

    /// <summary>Gets or sets the hour.</summary>
    public byte Hour { get; set; }

    /// <summary>Gets or sets the minute.</summary>
    public byte Minute { get; set; }

    /// <inheritdoc />
    public override string ToString() => string.Format(Resources.CastleSiegeScheduleSummary, this.State.GetEnumCaption(), CultureHelper.GetDayName(this.DayOfWeek), this.Hour, this.Minute);
}
