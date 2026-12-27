// <copyright file="IHostVisibleException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.IO;

/// <summary>
/// Marks an exception whose <see cref="Exception.Message"/> was written directly for the host
/// and should be shown verbatim by <c>AdminHostError.ForHost</c> instead of a generic fallback.
/// </summary>
public interface IHostVisibleException
{
}

/// <summary>
/// An exception whose message was written directly for the host.
/// </summary>
/// <param name="message">The host-visible error message.</param>
/// <param name="innerException">The optional inner exception.</param>
public sealed class HostVisibleException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException), IHostVisibleException
{
}

/// <summary>
/// An <see cref="ArgumentException"/> whose message was written directly for the host.
/// </summary>
/// <param name="message">The host-visible error message.</param>
/// <param name="paramName">The optional parameter name.</param>
/// <param name="innerException">The optional inner exception.</param>
public sealed class HostVisibleArgumentException(string message, string? paramName = null, Exception? innerException = null)
    : ArgumentException(message, paramName, innerException), IHostVisibleException
{
    /// <inheritdoc />
    public override string Message => string.IsNullOrEmpty(message) ? base.Message : message;
}

/// <summary>
/// An <see cref="IOException"/> whose message was written directly for the host.
/// </summary>
/// <param name="message">The host-visible error message.</param>
/// <param name="innerException">The optional inner exception.</param>
public sealed class HostVisibleIOException(string message, Exception? innerException = null)
    : IOException(message, innerException), IHostVisibleException
{
}

/// <summary>
/// A <see cref="PlatformNotSupportedException"/> whose message was written directly for the host.
/// </summary>
/// <param name="message">The host-visible error message.</param>
/// <param name="innerException">The optional inner exception.</param>
public sealed class HostVisiblePlatformNotSupportedException(string message, Exception? innerException = null)
    : PlatformNotSupportedException(message, innerException), IHostVisibleException
{
}
