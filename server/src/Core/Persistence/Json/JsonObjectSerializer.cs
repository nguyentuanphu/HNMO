// <copyright file="JsonObjectSerializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.BasicModel;

/// <summary>Writes stored objects to JSON.</summary>
/// <remarks>
/// Unconfirmed: the parameters. The spec has only the names of the methods.
/// Values which only the running game needs are written, too. A skill entry which has some of them can't be read again.
/// </remarks>
public class JsonObjectSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        ReferenceHandler = new RunningCallReferenceHandler(),
        Converters =
        {
            new LocalizedStringJsonConverter(),
            new OnlyWriteBelowRootConverter<ItemDefinition>(),
            new OnlyWriteBelowRootConverter<DropItemGroup>(),
            new OnlyWriteBelowRootConverter<Skill>(),
            new OnlyWriteBelowRootConverter<CharacterClass>(),
            new OnlyWriteBelowRootConverter<ItemLevelBonusTable>(),
            new OnlyWriteBelowRootConverter<ItemPriceDefinition>(),
            new OnlyWriteBelowRootConverter<ItemSlotType>(),
            new OnlyWriteBelowRootConverter<ItemOptionDefinition>(),
            new OnlyWriteBelowRootConverter<ItemOptionType>(),
            new OnlyWriteBelowRootConverter<ItemSetGroup>(),
            new OnlyWriteBelowRootConverter<ItemOptionCombinationBonus>(),
            new OnlyWriteBelowRootConverter<GameMapDefinition>(),
            new OnlyWriteBelowRootConverter<MonsterDefinition>(),
            new OnlyWriteBelowRootConverter<AttributeDefinition>(),
            new OnlyWriteBelowRootConverter<MagicEffectDefinition>(),
        },
    };

    /// <summary>Writes an object.</summary>
    /// <typeparam name="T">The type of the object.</typeparam>
    /// <param name="value">The object.</param>
    /// <param name="stream">The stream which gets the JSON as UTF-8.</param>
    /// <param name="referenceHandler">The handler which knows the objects which were written before. It has to give the same resolver each time.</param>
    public void Serialize<T>(T value, Stream stream, ReferenceHandler referenceHandler)
    {
        using var call = RunningCallReferenceHandler.Start(referenceHandler);
        JsonSerializer.Serialize(stream, value, Options);
    }

    /// <summary>Writes an object.</summary>
    /// <typeparam name="T">The type of the object.</typeparam>
    /// <param name="value">The object.</param>
    /// <param name="stream">The stream which gets the JSON as UTF-8.</param>
    /// <param name="referenceHandler">The handler which knows the objects which were written before. It has to give the same resolver each time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task SerializeAsync<T>(T value, Stream stream, ReferenceHandler referenceHandler, CancellationToken cancellationToken = default)
    {
        using var call = RunningCallReferenceHandler.Start(referenceHandler);
        await JsonSerializer.SerializeAsync(stream, value, Options, cancellationToken).ConfigureAwait(false);
    }
}
