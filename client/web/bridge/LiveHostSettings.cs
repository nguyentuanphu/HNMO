// <copyright file="LiveHostSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Collections.Concurrent;
using HNMO.Interfaces;

namespace HNMO.Web;

/// <summary>
/// The host settings as the access checks of web requests need them: read again only when the file changed, and never
/// waiting. A file that is there but can't be read keeps the last good settings, so a damaged file never opens the
/// management API wider. Callers share the returned settings and must not change them.
/// </summary>
/// <param name="path">The path to <c>hnmo-settings.json</c>.</param>
internal sealed class LiveHostSettings(string path)
{
    private static readonly ConcurrentDictionary<string, LiveHostSettings> Instances = new(StringComparer.Ordinal);

    private readonly object _gate = new();
    private HostSettings? _lastGood;
    private (DateTime WrittenUtc, long Length) _lastGoodStamp;

    /// <summary>Gets the reader of a settings file; all callers in this program share its last good settings.</summary>
    /// <param name="path">The path to <c>hnmo-settings.json</c>.</param>
    /// <returns>The reader.</returns>
    public static LiveHostSettings For(string path) => Instances.GetOrAdd(Path.GetFullPath(path), static full => new LiveHostSettings(full));

    /// <summary>Reads the settings.</summary>
    /// <param name="path">The path to <c>hnmo-settings.json</c>; empty without a settings file.</param>
    /// <returns>
    /// The settings, or <c>null</c> without a file. <c>Unreadable</c> when the file is there but was never readable since
    /// HNMO started: the caller must then refuse instead of taking the defaults.
    /// </returns>
    public static (HostSettings? Settings, bool Unreadable) Read(string? path) =>
        string.IsNullOrWhiteSpace(path) ? (null, false) : For(path).Read();

    /// <summary>Gets the management port for access checks; <c>-1</c> (refuse) while the settings are unreadable.</summary>
    /// <param name="path">The path to <c>hnmo-settings.json</c>.</param>
    /// <returns>The port, <c>0</c> without a management port or <c>-1</c>.</returns>
    public static int ReadManagementPort(string? path)
    {
        var (settings, unreadable) = Read(path);
        return unreadable ? -1 : ControlAccessPolicy.ResolveManagementControlPort(settings);
    }

    private (HostSettings? Settings, bool Unreadable) Read()
    {
        lock (this._gate)
        {
            try
            {
                // Throws for a missing file, unlike FileInfo.Exists, which also says "missing" for one we may not see.
                _ = File.GetAttributes(path);
                var file = new FileInfo(path);
                var stamp = (file.LastWriteTimeUtc, file.Length);
                if (this._lastGood is not null && stamp == this._lastGoodStamp)
                {
                    return (this._lastGood, false);
                }

                if (HostSettingsStore.TryLoadOnce(path) is { } loaded)
                {
                    this._lastGood = loaded;
                    this._lastGoodStamp = stamp;
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return (HostSettingsStore.DefaultsWhenMissing?.Invoke(), false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the last good settings below
            }

            return (this._lastGood, this._lastGood is null);
        }
    }
}
