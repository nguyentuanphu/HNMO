// <copyright file="LetterHeader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A letter without its text.</summary>
public class LetterHeader
{
    /// <summary>Gets or sets the identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the name of the sender.</summary>
    public string? SenderName { get; set; }

    /// <summary>Gets or sets the name of the receiver.</summary>
    public string? ReceiverName { get; set; }

    /// <summary>Gets or sets the subject.</summary>
    public string? Subject { get; set; }

    /// <summary>Gets or sets the time at which the letter was sent.</summary>
    public DateTime LetterDate { get; set; }

    /// <summary>Gets or sets a value indicating whether the letter was read.</summary>
    public bool ReadFlag { get; set; }
}
