// <copyright file="ClearMasterRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Limits;

/// <summary>Default stand-in for <see cref="IClearMasterRules"/> when Jewel Bank settings are inactive.</summary>
public sealed class ClearMasterRules : IClearMasterRules
{
    /// <summary>Gets the default instance.</summary>
    public static ClearMasterRules Instance { get; } = new();

    /// <inheritdoc />
    public ClearMasterSettings GetSettings(IGameContext context) => new();
}
