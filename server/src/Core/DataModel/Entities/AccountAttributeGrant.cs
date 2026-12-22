// <copyright file="AccountAttributeGrant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.AttributeSystem;

/// <summary>
/// An attribute which is granted to an account, for ever or until a certain time.
/// </summary>
public class AccountAttributeGrant
{
    /// <summary>Gets or sets the attribute.</summary>
    [Required]
    public virtual AttributeDefinition? Attribute { get; set; }

    /// <summary>Gets or sets the value.</summary>
    public float Value { get; set; }

    /// <summary>Gets or sets the end of the grant. Without an end the grant is permanent.</summary>
    public DateTime? ValidUntil { get; set; }

    /// <summary>Tells whether the grant is still valid. At the time of its end it is not.</summary>
    /// <param name="utcNow">The current time. As for the end, a local time is converted, and a time of unspecified kind counts as UTC.</param>
    /// <returns><c>true</c>, if the grant is valid.</returns>
    public bool IsValidAt(DateTime utcNow) => this.ValidUntil is not { } end || NormalizeUtc(end) > NormalizeUtc(utcNow);

    /// <inheritdoc />
    public override string ToString() => this.ValidUntil is { } end
        ? $"{this.Attribute}: {this.Value} (until {end:u})"
        : $"{this.Attribute}: {this.Value}";

    private static DateTime NormalizeUtc(DateTime time)
    {
        return time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime();
    }
}
