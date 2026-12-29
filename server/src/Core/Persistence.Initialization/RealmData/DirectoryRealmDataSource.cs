// <copyright file="DirectoryRealmDataSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

using System.IO;

/// <summary>Directory-backed <see cref="IRealmDataSource"/> enforcing relative-path containment and rejecting escaping links.</summary>
public sealed class DirectoryRealmDataSource : IRealmDataSource
{
    private readonly string _rootPath;
    private readonly string _rootWithSeparator;
    private readonly string _manifestPath;
    private readonly IRealmDataManifest? _manifestOverride;
    private IRealmDataManifest? _cachedManifest;

    /// <summary>Initializes a new instance of the <see cref="DirectoryRealmDataSource"/> class.</summary>
    /// <param name="rootDirectory">Root directory containing the realm data bundle.</param>
    /// <param name="manifestPath">Bundle-relative manifest path (defaults to <see cref="RealmDataManifestSerializer.DefaultFileName"/>).</param>
    /// <param name="manifest">Optional explicit manifest override (skips reading <paramref name="manifestPath"/>).</param>
    public DirectoryRealmDataSource(
        string rootDirectory,
        string manifestPath = RealmDataManifestSerializer.DefaultFileName,
        IRealmDataManifest? manifest = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        if (!RealmDataValidator.IsSafeRelativePath(manifestPath))
        {
            throw new ArgumentException($"Manifest path '{manifestPath}' must be a safe relative path.", nameof(manifestPath));
        }

        this._rootPath = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        this._rootWithSeparator = this._rootPath + Path.DirectorySeparatorChar;
        this._manifestPath = manifestPath;
        this._manifestOverride = manifest;
    }

    /// <summary>Gets the normalized full path to the bundle root directory.</summary>
    public string RootDirectory => this._rootPath;

    /// <inheritdoc />
    public IRealmDataManifest GetManifest()
    {
        if (this._manifestOverride is not null)
        {
            return this._manifestOverride;
        }

        return this._cachedManifest ??= RealmDataManifestSerializer.ReadFromSource(this, this._manifestPath);
    }

    /// <inheritdoc />
    public bool Exists(string relativePath)
        => this.TryResolveContainedFile(relativePath) is { } resolved && File.Exists(resolved);

    /// <inheritdoc />
    public byte[]? ReadAsset(string relativePath)
    {
        var resolved = this.TryResolveContainedFile(relativePath);
        if (resolved is null || !File.Exists(resolved))
        {
            return null;
        }

        return File.ReadAllBytes(resolved);
    }

    private string? TryResolveContainedFile(string? relativePath)
    {
        if (!RealmDataValidator.IsSafeRelativePath(relativePath))
        {
            return null;
        }

        var normalized = relativePath!.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(this._rootPath, normalized));
        if (!this.IsInsideRoot(combined))
        {
            return null;
        }

        if (this.HasEscapingLink(combined))
        {
            return null;
        }

        return combined;
    }

    private bool IsInsideRoot(string fullPath)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return fullPath.StartsWith(this._rootWithSeparator, comparison);
    }

    private bool HasEscapingLink(string fullPath)
    {
        var current = fullPath;
        while (this.IsInsideRoot(current))
        {
            FileSystemInfo? info = File.Exists(current)
                ? new FileInfo(current)
                : Directory.Exists(current)
                    ? new DirectoryInfo(current)
                    : null;

            if (info?.LinkTarget is { Length: > 0 })
            {
                var target = info.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
                if (target is null || !this.IsInsideRoot(Path.GetFullPath(target)))
                {
                    return true;
                }
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }

        return false;
    }
}
