// <copyright file="SharedAccountDetailsProblem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Why <see cref="SharedAccountDetails"/> can't be saved.</summary>
public enum SharedAccountDetailsProblem
{
    /// <summary>They can be saved.</summary>
    None,

    /// <summary>The e-mail address isn't valid.</summary>
    EMail,

    /// <summary>The language code doesn't have 2 or 3 letters.</summary>
    Language,

    /// <summary>The security code doesn't have 3 to 10 characters.</summary>
    SecurityCode,
}
