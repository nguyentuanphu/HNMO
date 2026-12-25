// <copyright file="IContextAwareRepositoryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>A provider whose repositories load into the context which is used.</summary>
public interface IContextAwareRepositoryProvider : IRepositoryProvider
{
    /// <summary>Gets the contexts which are used.</summary>
    IContextStack ContextStack { get; }
}
