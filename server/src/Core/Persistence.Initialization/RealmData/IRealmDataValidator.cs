// <copyright file="IRealmDataValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

/// <summary>Validates declarative realm data manifests for completeness, safety, and R0 locale compliance.</summary>
public interface IRealmDataValidator
{
    /// <summary>Validates <paramref name="manifest"/> and returns all discovered errors.</summary>
    /// <param name="manifest">The manifest to validate.</param>
    /// <returns>An empty list if valid; otherwise, one entry per validation failure.</returns>
    IReadOnlyList<string> Validate(IRealmDataManifest manifest);
}
