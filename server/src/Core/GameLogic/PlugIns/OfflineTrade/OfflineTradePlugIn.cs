// <copyright file="OfflineTradePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.OfflineTrade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Configures offline personal store sessions (<c>/offtrade</c>).</summary>
[Guid("6C9D4A10-8F3B-4B7E-A2D5-91E40C8A7F12")]
[PlugIn]
[Display(Name = nameof(PlugInResources.OfflineTradePlugIn_Name), Description = nameof(PlugInResources.OfflineTradePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class OfflineTradePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<OfflineTradeConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public OfflineTradeConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new OfflineTradeConfiguration();
}
