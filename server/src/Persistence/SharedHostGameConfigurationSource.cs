// <copyright file="SharedHostGameConfigurationSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using Microsoft.Extensions.Logging;

/// <summary>
/// The <see cref="GameConfiguration"/> source of the Shared Host, which has no world. Its database can still hold the
/// old world of Season 6.3 from before that season got a database of its own; nothing may read or change that one here,
/// so this source always says that there is none.
/// </summary>
/// <param name="logger">The logger.</param>
/// <param name="persistenceContextProvider">The persistence context provider.</param>
public sealed class SharedHostGameConfigurationSource(ILogger<SharedHostGameConfigurationSource> logger, IPersistenceContextProvider persistenceContextProvider)
    : DataSourceBase<GameConfiguration>(logger, persistenceContextProvider)
{
    /// <inheritdoc />
    protected override bool HasOwner => false;

    /// <inheritdoc />
    protected override IReadOnlyDictionary<Type, Func<GameConfiguration, IEnumerable>> TypeToEnumerables => GameConfigurationHelper.Enumerables;
}
