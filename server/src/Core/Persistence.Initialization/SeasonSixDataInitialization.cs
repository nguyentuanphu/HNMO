// <copyright file="SeasonSixDataInitialization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>Writes the first data of Season 6. Season 9 and the Arena start with it, too.</summary>
/// <param name="contextProvider">The provider of the contexts.</param>
/// <param name="content">The content of the game.</param>
/// <param name="loggerFactory">The logger factory.</param>
[Guid("9C21C359-F192-4AF5-8C05-1AC4AFD10897")]
[PlugIn]
public class SeasonSixDataInitialization(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory)
    : DataInitializationBase(contextProvider, content, loggerFactory)
{
    /// <summary>The key of the version.</summary>
    public const string Id = "season6";

    /// <inheritdoc />
    public override string Key => Id;

    /// <inheritdoc />
    public override string Caption => "1.04d - Season 6 Episode 3";

    /// <inheritdoc />
    protected override IReadOnlyList<GameClientProfile> Clients => GameClientProfile.SeasonSix;
}
