// <copyright file="GameNamePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Stores the public game name, social links, and brand customization settings.</summary>
[Guid("5B7E2C1A-9D43-4F6E-8A21-3C0F7D9B4E62")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GameNamePlugIn_Name), Description = nameof(PlugInResources.GameNamePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GameNamePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<GameNameConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public GameNameConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new GameNameConfiguration();
}
