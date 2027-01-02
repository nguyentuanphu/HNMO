// <copyright file="ClientPack.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>One data pack as the signed manifest describes it.</summary>
/// <param name="Name">The file name inside <c>Data</c>.</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Sha256">The hash of the whole file.</param>
/// <param name="EntryCount">The number of files inside.</param>
/// <param name="IndexOffset">Where the index begins.</param>
/// <param name="IndexSha256">The hash of the index.</param>
public sealed record ClientPack(string Name, long Size, string Sha256, uint EntryCount, long IndexOffset, string IndexSha256);
