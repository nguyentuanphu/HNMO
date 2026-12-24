// <copyright file="RageFighterCharacterCardDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Lets an account create characters of the class Rage Fighter.</summary>
[Guid("AAFBDBF5-82EE-48B3-8A73-882926519409")]
[PlugIn]
public class RageFighterCharacterCardDeliveryPlugIn() : CharacterCardDeliveryPlugInBase("Rage Fighter Character Card", 24);
