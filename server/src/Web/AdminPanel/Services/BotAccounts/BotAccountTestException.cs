// <copyright file="BotAccountTestException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

/// <summary>
/// A step of the test with real accounts went wrong.
/// </summary>
/// <param name="english">What went wrong, in English.</param>
/// <param name="vietnamese">What went wrong, in Vietnamese.</param>
internal sealed class BotAccountTestException(string english, string vietnamese) : Exception(english)
{
    /// <summary>Gets what went wrong, in Vietnamese.</summary>
    public string Vietnamese { get; } = vietnamese;
}
