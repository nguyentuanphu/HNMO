// <copyright file="RageFighterCharacterCardDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets an account create characters of the class Rage Fighter.</summary>
[Guid("AAFBDBF5-82EE-48B3-8A73-882926519409")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RageFighterCharacterCardDeliveryPlugIn_Name), Description = nameof(PlugInResources.RageFighterCharacterCardDeliveryPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class RageFighterCharacterCardDeliveryPlugIn() : CharacterCardDeliveryPlugInBase(new(169, 14), 24);
