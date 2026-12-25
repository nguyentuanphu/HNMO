// <copyright file="LetterHeader.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Model;

/// <summary>The part which isn't generated. The name of the receiver isn't stored, only its identifier.</summary>
public partial class LetterHeader
{
    /// <summary>Gets or sets the identifier of the character which got the letter.</summary>
    public Guid ReceiverId { get; set; }
}
