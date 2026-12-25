// <copyright file="DatabaseRole.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Who uses the database. Each has a login with only the rights which it needs.</summary>
public enum DatabaseRole
{
    /// <summary>The owner.</summary>
    Admin,

    /// <summary>Who stores the accounts.</summary>
    Account,

    /// <summary>Who reads the configuration.</summary>
    Configuration,

    /// <summary>Who stores the guilds.</summary>
    Guild,

    /// <summary>Who stores the friends.</summary>
    Friend,
}
