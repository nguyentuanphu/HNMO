// <copyright file="FruitConsumptionResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows what eating a fruit did.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.FruitConsumptionResultPlugIn_Name), Description = nameof(PlugInResources.FruitConsumptionResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0B4D7CA8-181B-4AB5-9522-C826F6311CD8")]
public class FruitConsumptionResultPlugIn(RemotePlayer player) : IFruitConsumptionResponsePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResponseAsync(FruitConsumptionResult result, ushort statPoints, AttributeDefinition statAttribute)
        => player.Connection.SendFruitConsumptionResponseAsync(GetResult(result), statPoints, GetStatType(statAttribute));

    private static FruitConsumptionResponse.FruitConsumptionResult GetResult(FruitConsumptionResult result) => result switch
    {
        FruitConsumptionResult.PreventedByEquippedItems => FruitConsumptionResponse.FruitConsumptionResult.PreventedByEquippedItems,
        FruitConsumptionResult.PlusPreventedByMaximum => FruitConsumptionResponse.FruitConsumptionResult.PlusPreventedByMaximum,
        FruitConsumptionResult.MinusPreventedByMaximum => FruitConsumptionResponse.FruitConsumptionResult.MinusPreventedByMaximum,
        FruitConsumptionResult.MinusPreventedByDefault => FruitConsumptionResponse.FruitConsumptionResult.MinusPreventedByDefault,
        _ => (FruitConsumptionResponse.FruitConsumptionResult)result,
    };

    private static FruitConsumptionResponse.FruitStatType GetStatType(AttributeDefinition stat) => stat.GetCharacterStatAttribute() switch
    {
        CharacterStatAttribute.Strength => FruitConsumptionResponse.FruitStatType.Strength,
        CharacterStatAttribute.Agility => FruitConsumptionResponse.FruitStatType.Agility,
        CharacterStatAttribute.Vitality => FruitConsumptionResponse.FruitStatType.Vitality,
        CharacterStatAttribute.Energy => FruitConsumptionResponse.FruitStatType.Energy,
        _ => FruitConsumptionResponse.FruitStatType.Leadership,
    };
}
