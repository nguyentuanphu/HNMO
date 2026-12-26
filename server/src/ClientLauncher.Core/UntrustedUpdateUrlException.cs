// <copyright file="UntrustedUpdateUrlException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;

/// <summary>
/// Thrown when an update manifest or file URL does not use <c>https://</c> (or loopback <c>http://</c> for local testing).
/// Derives from <see cref="InvalidOperationException"/> so <see cref="LauncherFailureMessages"/> can display
/// a specific HTTPS transport message instead of treating it as a corrupt update file.
/// </summary>
public sealed class UntrustedUpdateUrlException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UntrustedUpdateUrlException"/> class.
    /// </summary>
    /// <param name="message">Diagnostic description of the rejected URL.</param>
    public UntrustedUpdateUrlException(string message)
        : base(message)
    {
    }
}
