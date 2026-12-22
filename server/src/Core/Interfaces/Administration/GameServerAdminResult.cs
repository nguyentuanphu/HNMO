// <copyright file="GameServerAdminResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The result of an administrative operation.</summary>
/// <param name="Succeeded">If set to <c>true</c>, it succeeded.</param>
/// <param name="Code">A code for programs.</param>
/// <param name="Message">A message for people.</param>
public sealed record GameServerAdminResult(bool Succeeded, string Code, string Message)
{
    /// <summary>Creates the result of a success.</summary>
    /// <param name="message">The message.</param>
    /// <param name="code">The code.</param>
    /// <returns>The result.</returns>
    public static GameServerAdminResult Ok(string message, string code = "ok") => new(true, code, message);

    /// <summary>Creates the result of a failure.</summary>
    /// <param name="code">The code.</param>
    /// <param name="message">The message.</param>
    /// <returns>The result.</returns>
    public static GameServerAdminResult Fail(string code, string message) => new(false, code, message);
}
