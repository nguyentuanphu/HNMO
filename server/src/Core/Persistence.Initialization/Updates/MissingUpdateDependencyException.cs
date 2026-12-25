// <copyright file="MissingUpdateDependencyException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

/// <summary>An update needs others which aren't there.</summary>
/// <param name="plugin">The update.</param>
/// <param name="missingDependencies">The keys of the others.</param>
public class MissingUpdateDependencyException(IConfigurationUpdatePlugIn plugin, IEnumerable<Guid> missingDependencies)
    : InvalidOperationException($"Update '{plugin.Name}' depends on update(s) that are neither installed nor available: {string.Join(", ", missingDependencies.Distinct())}.");
