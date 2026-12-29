// <copyright file="LordsMixLimitPeriod.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>The period over which <see cref="CastleSiegeConfiguration.LordsMixLimit"/> applies.</summary>
public enum LordsMixLimitPeriod
{
    /// <summary>Per UTC day.</summary>
    Day = 0,

    /// <summary>Per Castle Siege cycle.</summary>
    SiegeCycle = 1,
}
