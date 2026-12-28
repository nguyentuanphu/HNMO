// <copyright file="CreationAutoFields.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

/// <summary>Renders creation-mode fields excluding <c>[HiddenAtCreation]</c> properties (§2.1.3).</summary>
public sealed class CreationAutoFields : AutoFields
{
    /// <inheritdoc />
    protected override bool IsCreationMode => true;
}
