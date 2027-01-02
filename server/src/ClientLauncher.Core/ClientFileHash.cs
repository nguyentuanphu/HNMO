// <copyright file="ClientFileHash.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>The hash of a file, or why it could not be read.</summary>
/// <param name="Sha256">The lower-case hash, or <c>null</c> if the file could not be read.</param>
/// <param name="Error">Why the file could not be read, or <c>null</c>.</param>
public sealed record ClientFileHash(string? Sha256, Exception? Error);
