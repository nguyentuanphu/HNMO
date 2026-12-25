// <copyright file="CachingEntityFrameworkContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>A context which gets the configuration from the memory instead of the database. The repositories recognize it by its type.</summary>
/// <param name="context">The context of the database.</param>
/// <param name="repositoryProvider">The provider of the repositories.</param>
/// <param name="logger">The logger.</param>
/// <param name="changeListener">Is told about stored changes of the configuration.</param>
/// <param name="isOwner">If set to <c>true</c>, the context of the database is disposed with this one.</param>
public class CachingEntityFrameworkContext(DbContext context, IContextAwareRepositoryProvider repositoryProvider, ILogger<CachingEntityFrameworkContext> logger, IConfigurationChangeListener? changeListener = null, bool isOwner = true)
    : EntityFrameworkContextBase(context, repositoryProvider, logger, changeListener, isOwner);
