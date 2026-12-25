// <copyright file="DeveloperHubAddress.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The address of the hub of the developer. Stands in for the HNMO original until it moves here.</summary>
public static class DeveloperHubAddress
{
    private const string Usual = "https://api.muhnmo.com";

    /// <summary>Finds the address.</summary>
    /// <param name="value">The value of <c>HNMO_DEVELOPER_HUB</c>; without one, it's the usual address.</param>
    /// <returns>The address, without a slash at the end.</returns>
    /// <exception cref="ArgumentException">It's no web address, or it isn't encrypted and leaves this computer.</exception>
    public static string Resolve(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Usual;
        }

        var text = value.Trim();
        return Uri.TryCreate(text, UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttps || (address.Scheme == Uri.UriSchemeHttp && address.IsLoopback))
            ? text.TrimEnd('/')
            : throw new ArgumentException("The address of the hub must begin with https://. Only on this computer http:// is allowed, too.", nameof(value));
    }
}
