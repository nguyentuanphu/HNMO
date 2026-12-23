// <copyright file="EvilSpiritAnimationCounterStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AnimationCounters;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Each use of an Evil Spirit counts.</summary>
[PlugIn]
[Guid("CDACDEBF-C2FF-466C-A926-4A76DA2A2DDB")]
public class EvilSpiritAnimationCounterStrategy : SkillAnimationCounterStrategyBase
{
    /// <inheritdoc />
    public override short Key => 9;

    /// <inheritdoc />
    public override bool IsAnimationCounted(byte animationCounter) => true;
}
