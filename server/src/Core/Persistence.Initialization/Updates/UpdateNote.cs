// <copyright file="UpdateNote.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;

/// <summary>What the database knows about an installed update.</summary>
internal static class UpdateNote
{
    /// <summary>Notes that an update is installed now.</summary>
    /// <param name="note">The note.</param>
    /// <param name="update">The update.</param>
    public static void Write(ConfigurationUpdate note, IConfigurationUpdatePlugIn update)
    {
        (note.Key, note.Version) = (update.Key, update.Version);
        (note.Name, note.Description) = (update.Name, update.Description);
        (note.CreatedAt, note.UpdatedAt, note.InstalledAt) = (update.CreatedAt, update.UpdatedAt, DateTime.UtcNow);
    }
}
