// <copyright file="ISocialTestAccounts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

/// <summary>First data which can have two more accounts, for tests of guilds and friends.</summary>
public interface ISocialTestAccounts
{
    /// <summary>Gets or sets a value indicating whether these accounts are made. They only come together with the other accounts for tests.</summary>
    bool CreateSocialTestAccounts { get; set; }
}
