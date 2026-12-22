// <copyright file="RepositoryNotFoundException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>There is no fitting repository for a type.</summary>
[Serializable]
public class RepositoryNotFoundException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="RepositoryNotFoundException"/> class.</summary>
    public RepositoryNotFoundException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RepositoryNotFoundException"/> class.</summary>
    /// <param name="message">The message.</param>
    public RepositoryNotFoundException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RepositoryNotFoundException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public RepositoryNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RepositoryNotFoundException"/> class for a type without a repository.</summary>
    /// <param name="type">The type.</param>
    public RepositoryNotFoundException(Type type)
        : base($"Repository for type {type} not found.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RepositoryNotFoundException"/> class for a repository of another type.</summary>
    /// <param name="type">The type of the objects.</param>
    /// <param name="specialRepositoryType">The requested type of the repository.</param>
    public RepositoryNotFoundException(Type type, Type specialRepositoryType)
        : base($"Repository for type {type} does not implement {specialRepositoryType}.")
    {
    }
}
