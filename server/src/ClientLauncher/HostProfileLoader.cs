// <copyright file="HostProfileLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

/// <summary>
/// Reads and validates <see cref="HostProfile.FileName"/>.
/// </summary>
public static class HostProfileLoader
{
    private const int MaxHostNameLength = 253;
    private const int MaxLabelLength = 63;
    private const long MaxFileSize = 64 * 1024;

    /// <summary>
    /// Gets the folder of the launcher executable (not the working directory, which a shortcut may change).
    /// </summary>
    public static string LauncherDirectory => AppContext.BaseDirectory;

    /// <summary>
    /// Gets the path of the profile inside the given folder.
    /// </summary>
    /// <param name="directory">The folder.</param>
    /// <returns>The full path.</returns>
    public static string GetFilePath(string directory) => Path.GetFullPath(Path.Combine(directory, HostProfile.FileName));

    /// <summary>
    /// Loads the profile next to the launcher executable.
    /// </summary>
    /// <returns>The result.</returns>
    public static HostProfileResult Load() => Load(LauncherDirectory);

    /// <summary>
    /// Loads the profile from the given folder.
    /// </summary>
    /// <param name="directory">The folder.</param>
    /// <returns>The result.</returns>
    public static HostProfileResult Load(string directory)
    {
        var path = GetFilePath(directory);
        if (!File.Exists(path))
        {
            return new HostProfileResult(HostProfileStatus.Missing, path, null, null);
        }

        string json;
        try
        {
            if (new FileInfo(path).Length > MaxFileSize)
            {
                return Invalid(path, $"The file is larger than {MaxFileSize / 1024} KB.");
            }

            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Invalid(path, $"The file can't be read: {ex.Message}");
        }

        return Parse(json, path);
    }

    /// <summary>
    /// Parses and validates the content of a profile.
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="filePath">The path, for the result.</param>
    /// <returns>The result, <see cref="HostProfileStatus.Valid"/> or <see cref="HostProfileStatus.Invalid"/>.</returns>
    public static HostProfileResult Parse(string json, string filePath)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            return Invalid(filePath, $"The file is not valid JSON: {ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Invalid(filePath, "The file must contain a JSON object.");
            }

            if (!TryGet(root, "schemaVersion", out var schemaElement))
            {
                return Invalid(filePath, "\"schemaVersion\" is missing.");
            }

            if (schemaElement.ValueKind != JsonValueKind.Number || !schemaElement.TryGetInt32(out var schemaVersion) || schemaVersion != HostProfile.SupportedSchemaVersion)
            {
                return Invalid(filePath, $"\"schemaVersion\" must be {HostProfile.SupportedSchemaVersion}, but is {schemaElement.GetRawText()}.");
            }

            if (!TryGet(root, "displayName", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
            {
                return Invalid(filePath, "\"displayName\" is missing or not a text.");
            }

            var displayName = nameElement.GetString()!.Trim();
            if (displayName.Length == 0)
            {
                return Invalid(filePath, "\"displayName\" is empty.");
            }

            if (displayName.Length > HostProfile.MaxDisplayNameLength)
            {
                return Invalid(filePath, $"\"displayName\" is longer than {HostProfile.MaxDisplayNameLength} characters.");
            }

            if (displayName.Any(char.IsControl))
            {
                return Invalid(filePath, "\"displayName\" contains control characters.");
            }

            if (!TryGet(root, "host", out var hostElement) || hostElement.ValueKind != JsonValueKind.String)
            {
                return Invalid(filePath, "\"host\" is missing or not a text.");
            }

            var host = hostElement.GetString()!;
            if (ValidateHost(host) is { } hostError)
            {
                return Invalid(filePath, $"\"host\" {hostError}");
            }

            if (!TryGet(root, "port", out var portElement) || portElement.ValueKind != JsonValueKind.Number)
            {
                return Invalid(filePath, "\"port\" is missing or not a number.");
            }

            if (!portElement.TryGetInt32(out var port) || port is < 1 or > 65535)
            {
                return Invalid(filePath, $"\"port\" must be a whole number from 1 to 65535, but is {portElement.GetRawText()}.");
            }

            return new HostProfileResult(HostProfileStatus.Valid, filePath, new HostProfile(displayName, host, port), null);
        }
    }

    /// <summary>
    /// Checks that the host is a DNS host name or an IP literal, without scheme, path, port or spaces.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <returns><c>null</c> when valid; otherwise what is wrong, phrased to follow the field name.</returns>
    public static string? ValidateHost(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return "is empty.";
        }

        if (host.Any(char.IsWhiteSpace))
        {
            return $"'{host}' must not contain spaces.";
        }

        if (host.Contains("://", StringComparison.Ordinal) || host.Contains('/', StringComparison.Ordinal) || host.Contains('\\', StringComparison.Ordinal))
        {
            return $"'{host}' must be only a host name or IP address, without scheme or path (e.g. play.example.com).";
        }

        if (host.Contains(':', StringComparison.Ordinal))
        {
            // Only an IPv6 literal may contain colons; a port belongs in "port".
            return IPAddress.TryParse(host, out var v6) && v6.AddressFamily == AddressFamily.InterNetworkV6
                ? null
                : $"'{host}' is not a valid host; put the port in \"port\", not in \"host\".";
        }

        var labels = host.Split('.');
        if (labels.All(l => l.Length > 0 && l.All(char.IsAsciiDigit)))
        {
            // Looks like an IPv4 address: it must be a full dotted quad.
            return labels.Length == 4 && labels.All(l => l.Length <= 3 && int.Parse(l, CultureInfo.InvariantCulture) <= 255)
                ? null
                : $"'{host}' is not a valid IPv4 address.";
        }

        var name = host.EndsWith('.') ? host[..^1] : host;
        if (name.Length is 0 or > MaxHostNameLength)
        {
            return $"'{host}' is not a valid host name.";
        }

        foreach (var label in name.Split('.'))
        {
            if (label.Length is 0 or > MaxLabelLength
                || label.StartsWith('-')
                || label.EndsWith('-')
                || !label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                return $"'{host}' is not a valid host name.";
            }
        }

        return null;
    }

    private static bool TryGet(JsonElement root, string name, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static HostProfileResult Invalid(string filePath, string error) =>
        new(HostProfileStatus.Invalid, filePath, null, error);
}
