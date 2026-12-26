// <copyright file="IHostVisibleException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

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
public sealed class HostVisibleException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException), IHostVisibleException
{
}
