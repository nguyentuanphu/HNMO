// <copyright file="SocketOptionViewModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.ItemEdit;

using HNMO.DataModel.Configuration.Items;

/// <summary>Pairs an <see cref="ItemOptionDefinition"/> with an <see cref="IncreasableItemOption"/> for socket UI (§2.1.3).</summary>
/// <param name="Definition">The item option definition.</param>
/// <param name="Option">The increasable item option.</param>
public sealed record SocketOptionViewModel(ItemOptionDefinition Definition, IncreasableItemOption Option)
{
    /// <summary>Formats the socket option display label.</summary>
    /// <returns>The formatted display text.</returns>
    public override string ToString()
    {
        var defName = this.Definition.Name.ToString();
        var optName = this.Option.PowerUpDefinition?.TargetAttribute?.Designation ?? this.Option.Number.ToString();
        return string.IsNullOrWhiteSpace(defName) ? optName : $"{defName}: {optName}";
    }
}
