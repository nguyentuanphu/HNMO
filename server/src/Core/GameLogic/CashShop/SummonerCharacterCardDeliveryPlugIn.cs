// <copyright file="SummonerCharacterCardDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Lets an account create characters of the class Summoner.</summary>
[Guid("17CF1AEA-92FE-468E-ABBA-A08A4710BC99")]
[PlugIn]
public class SummonerCharacterCardDeliveryPlugIn() : CharacterCardDeliveryPlugInBase("Summoner Character Card", 20);
