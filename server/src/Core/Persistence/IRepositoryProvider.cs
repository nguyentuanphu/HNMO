// <copyright file="IRepositoryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Knows the repositories of all types.</summary>
public interface IRepositoryProvider
{
    /// <summary>Gets a repository.</summary>
    /// <param name="objectType">The type of its objects.</param>
    /// <returns>The repository, if there is one.</returns>
    IRepository? GetRepository(Type objectType);

    /// <summary>Gets a repository.</summary>
    /// <typeparam name="T">The type of its objects.</typeparam>
    /// <returns>The repository, if there is one.</returns>
    IRepository<T>? GetRepository<T>()
        where T : class;

    /// <summary>Gets a repository with additional methods.</summary>
    /// <typeparam name="T">The type of its objects.</typeparam>
    /// <typeparam name="TRepository">The type of the repository.</typeparam>
    /// <returns>The repository, if there is one.</returns>
    /// <exception cref="RepositoryNotFoundException">The repository has another type.</exception>
    TRepository? GetRepository<T, TRepository>()
        where T : class
        where TRepository : class;
}
