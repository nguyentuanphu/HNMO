// <copyright file="ReUsePolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>When an <see cref="IdGenerator"/> uses returned identifiers again.</summary>
public enum ReUsePolicy
{
    /// <summary>With the next request.</summary>
    ReUseOnNextRetrieve = 0,

    /// <summary>When all other identifiers are used.</summary>
    ReUseWhenExceeded = 1,
}
