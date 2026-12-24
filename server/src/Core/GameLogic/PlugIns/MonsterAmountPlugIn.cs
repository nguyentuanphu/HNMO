// <copyright file="MonsterAmountPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Has the settings for the number of monsters on the maps.</summary>
/// <remarks>Unconfirmed: it's only for monsters which are always there, not for those of events, and a map uses it when it's made.</remarks>
[Guid("8C2F4E71-3B6A-4D95-A0E8-6F1D2C7B9A34")]
[PlugIn]
public class MonsterAmountPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<MonsterAmountConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public MonsterAmountConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MonsterAmountConfiguration();
}
