// <copyright file="DataProtectionKeyStoreContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;

/// <summary>
/// Abstraction for persisting ASP.NET Core DataProtection XML keys in a shared store (such as PostgreSQL)
/// so active and standby nodes sharing the database share one key ring.
/// </summary>
public interface IDataProtectionKeyStore
{
    /// <summary>Reads all stored DataProtection XML key documents ordered by insertion id.</summary>
    /// <returns>Read-only list of serialized XML strings.</returns>
    IReadOnlyList<string> GetAllXmlElements();

    /// <summary>Persists a new DataProtection XML key document.</summary>
    /// <param name="xml">Serialized XML key element.</param>
    /// <param name="friendlyName">Key friendly name.</param>
    void StoreXmlElement(string xml, string friendlyName);
}

/// <summary>
/// Process-wide opt-in registry decoupling <c>HNMO.Web.AdminPanel</c> from <c>HNMO.Persistence.EntityFramework</c>.
/// </summary>
public static class DataProtectionKeyStoreRegistry
{
    /// <summary>Environment variable opting DataProtection key storage into PostgreSQL.</summary>
    public const string StoreInDatabaseEnvVar = "HNMO_DP_KEYS_IN_DB";

    /// <summary>Gets the configured shared DataProtection key store, or <see langword="null"/> when file-based storage is used.</summary>
    public static IDataProtectionKeyStore? Current { get; private set; }

    /// <summary>Configures the active shared DataProtection key store.</summary>
    /// <param name="store">The store instance, or <see langword="null"/> to revert to local file storage.</param>
    public static void Configure(IDataProtectionKeyStore? store) => Current = store;

    /// <summary>
    /// Determines whether DataProtection keys should be persisted in PostgreSQL instead of local disk.
    /// Defaults to <see langword="false"/> for single-node local installs; enabled when <paramref name="databaseMode"/>
    /// is <c>external</c> or <see cref="StoreInDatabaseEnvVar"/> is <c>1</c>/<c>true</c>.
    /// </summary>
    /// <param name="databaseMode">Configured host database mode (<c>local</c> or <c>external</c>).</param>
    /// <param name="envVar">Value of <see cref="StoreInDatabaseEnvVar"/>.</param>
    /// <returns><see langword="true"/> when keys should be stored in PostgreSQL.</returns>
    public static bool ShouldStoreKeysInDatabase(string? databaseMode, string? envVar)
    {
        if (!string.IsNullOrWhiteSpace(envVar))
        {
            var trimmed = envVar.Trim();
            if (string.Equals(trimmed, "0", StringComparison.Ordinal)
                || string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.Equals(trimmed, "1", StringComparison.Ordinal)
                || string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return string.Equals(databaseMode?.Trim(), "external", StringComparison.OrdinalIgnoreCase);
    }
}
