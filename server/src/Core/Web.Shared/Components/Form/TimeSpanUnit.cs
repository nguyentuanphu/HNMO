// <copyright file="TimeSpanUnit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

/// <summary>Ordered duration units for <c>TimeSpanField</c> (§5.1.2).</summary>
public enum TimeSpanUnit
{
    /// <summary>Days (1 day).</summary>
    Days,

    /// <summary>Hours (1 hour).</summary>
    Hours,

    /// <summary>Minutes (1 minute).</summary>
    Minutes,

    /// <summary>Seconds (1 second).</summary>
    Seconds,

    /// <summary>Milliseconds (1 millisecond).</summary>
    Milliseconds,
}
