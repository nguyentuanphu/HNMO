// <copyright file="UnlockRageFighterAtLevel150.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.UnlockCharacterClass;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Unlocks the rage fighter at level 150.</summary>
[Guid("2DFFD752-7652-4FA2-93D2-9890CA0F04F2")]
[PlugIn]
public class UnlockRageFighterAtLevel150() : UnlockCharacterAtLevelBase(24, 150);
