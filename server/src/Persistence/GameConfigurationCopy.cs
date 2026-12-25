// <copyright file="GameConfigurationCopy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Json;

/// <summary>
/// Makes a copy of the game settings which has nothing to do with the original any more.
/// </summary>
public static class GameConfigurationCopy
{
    /// <summary>
    /// Copies the game settings the way a backup and its restore do.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The copy. Its objects are the plain ones which the memory persistence works with.</returns>
    public static async ValueTask<GameConfiguration> CreateAsync(GameConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var plain = configuration switch
        {
            BasicModel.GameConfiguration basic => basic,
            IConvertibleTo<BasicModel.GameConfiguration> convertible => convertible.Convert(),
            _ => throw new ArgumentException($"Game settings of the type {configuration.GetType()} can't be copied.", nameof(configuration)),
        };

        using var stream = new MemoryStream();
        await new JsonObjectSerializer().SerializeAsync(plain, stream, cancellationToken).ConfigureAwait(false);
        stream.Position = 0;
        return new JsonObjectDeserializer().Deserialize<BasicModel.GameConfiguration>(stream, new IdReferenceHandler())
            ?? throw new InvalidOperationException("The copy of the game settings is empty.");
    }
}
