// <copyright file="MyModelCacheKeyFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

/// <summary>Gives each type which is edited a model of its own.</summary>
public class MyModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <inheritdoc />
    public object Create(DbContext context, bool designTime)
        => context is TypedContext typedContext ? (typeof(TypedContext), typedContext.EditType, designTime) : (context.GetType(), designTime);
}
