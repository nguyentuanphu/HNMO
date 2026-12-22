// <copyright file="LetterBody.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The body of a letter.
/// </summary>
[AggregateRoot]
public class LetterBody
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the header.</summary>
    [Required]
    public virtual LetterHeader? Header { get; set; }

    /// <summary>Gets or sets the message.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Gets or sets the rotation.</summary>
    public byte Rotation { get; set; }

    /// <summary>Gets or sets the animation.</summary>
    public byte Animation { get; set; }

    /// <summary>Gets or sets the appearance of the sender.</summary>
    [MemberOfAggregate]
    public virtual AppearanceData? SenderAppearance { get; set; }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the empty text without a header.</remarks>
    public override string ToString() => this.Header?.ToString() ?? string.Empty;
}
