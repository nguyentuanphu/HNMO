// <copyright file="MasterSkillRoot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A root of master skills.
/// </summary>
[Cloneable]
public partial class MasterSkillRoot
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <inheritdoc />
    public override string? ToString() => this.Name.ToString();
}
