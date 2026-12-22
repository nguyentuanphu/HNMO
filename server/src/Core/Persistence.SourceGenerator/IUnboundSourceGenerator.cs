// <copyright file="IUnboundSourceGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.SourceGenerator;

/// <summary>Creates source files without a compilation.</summary>
public interface IUnboundSourceGenerator
{
    /// <summary>Creates the files.</summary>
    /// <returns>The names of the types and their source.</returns>
    IEnumerable<(string Name, string Source)> GenerateSources();
}
