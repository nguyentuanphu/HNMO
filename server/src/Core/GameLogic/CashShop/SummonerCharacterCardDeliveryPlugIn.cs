// <copyright file="SummonerCharacterCardDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets an account create characters of the class Summoner.</summary>
[Guid("17CF1AEA-92FE-468E-ABBA-A08A4710BC99")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SummonerCharacterCardDeliveryPlugIn_Name), Description = nameof(PlugInResources.SummonerCharacterCardDeliveryPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SummonerCharacterCardDeliveryPlugIn() : CharacterCardDeliveryPlugInBase(new(91, 14), 20);
