// <copyright file="HostStartCore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.HostStart
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.RegularExpressions;
    using Org.BouncyCastle.Crypto.Parameters;
    using Org.BouncyCastle.Crypto.Signers;
    using Org.BouncyCastle.OpenSsl;

    /// <summary>
    /// Validated host server profile extracted from the attached trailer of a host start file.
    /// Contains only display name, connect host, port, and optional season — never a path, command, or download URL.
    /// </summary>
    public sealed class HostStartProfile
    {
        /// <summary>Fixed official HNMO client download URL (never read from the profile trailer).</summary>
        public const string OfficialClientDownloadUrl = "https://hnmo.au/download/client";

        /// <summary>Fixed official HNMO client package manifest URL (never read from the profile trailer).</summary>
        public const string OfficialManifestUrl = "https://hnmo.au/api/client-manifest";

        /// <summary>Maximum allowed trailer JSON payload size in bytes.</summary>
        public const int MaxTrailerBytes = 2048;

        /// <summary>Trailing magic marker identifying an attached host profile.</summary>
        public static readonly byte[] TrailerMagic = Encoding.ASCII.GetBytes("HNMOPROF");

        private static readonly Regex HostRegex = new Regex(
            @"^[A-Za-z0-9\.\-\:]{1,253}$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly HashSet<string> AllowedSeasons = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "s6", "s9", "arena", "classic",
        };

        /// <summary>Initializes a new instance of the <see cref="HostStartProfile"/> class.</summary>
        public HostStartProfile(string displayName, string host, int port, string? season)
        {
            this.DisplayName = displayName;
            this.Host = host;
            this.Port = port;
            this.Season = season;
        }

        /// <summary>Gets the validated host display name (1..48 characters).</summary>
        public string DisplayName { get; }

        /// <summary>Gets the validated connect host name or IP literal.</summary>
        public string Host { get; }

        /// <summary>Gets the validated TCP port (1..65535).</summary>
        public int Port { get; }

        /// <summary>Gets the optional validated season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
        public string? Season { get; }

        /// <summary>Formats a strict <c>hnmo-server.json</c> payload (schemaVersion 1).</summary>
        public string ToServerProfileJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"schemaVersion\":1,\"displayName\":");
            AppendJsonString(sb, this.DisplayName);
            sb.Append(",\"host\":");
            AppendJsonString(sb, this.Host);
            sb.Append(",\"port\":");
            sb.Append(this.Port);
            if (!string.IsNullOrEmpty(this.Season))
            {
                sb.Append(",\"season\":");
                AppendJsonString(sb, this.Season!);
            }

            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>
        /// Reads and strictly validates a profile trailer appended to the end of an executable byte stream.
        /// Rejects unknown fields (such as URLs, paths, or commands), invalid ports, or malformed lengths.
        /// </summary>
        public static bool TryReadTrailer(byte[] exeBytes, out HostStartProfile? profile, out string error)
        {
            profile = null;
            error = string.Empty;

            var footerLen = 4 + TrailerMagic.Length;
            if (exeBytes == null || exeBytes.Length < footerLen)
            {
                error = "missing-trailer";
                return false;
            }

            var magicOffset = exeBytes.Length - TrailerMagic.Length;
            for (var i = 0; i < TrailerMagic.Length; i++)
            {
                if (exeBytes[magicOffset + i] != TrailerMagic[i])
                {
                    error = "invalid-magic";
                    return false;
                }
            }

            var lenOffset = magicOffset - 4;
            var jsonLen = BitConverter.ToInt32(exeBytes, lenOffset);
            if (jsonLen <= 0 || jsonLen > MaxTrailerBytes || jsonLen > lenOffset)
            {
                error = "invalid-length";
                return false;
            }

            var json = Encoding.UTF8.GetString(exeBytes, lenOffset - jsonLen, jsonLen);
            return TryParseStrictJson(json, out profile, out error);
        }

        /// <summary>Parses and validates a strict flat JSON object containing only allowed fields.</summary>
        public static bool TryParseStrictJson(string json, out HostStartProfile? profile, out string error)
        {
            profile = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaxTrailerBytes)
            {
                error = "invalid-json";
                return false;
            }

            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            var trimmed = json.Trim();
            if (trimmed.Length < 2 || trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}')
            {
                error = "invalid-json";
                return false;
            }

            var matches = Regex.Matches(
                trimmed.Substring(1, trimmed.Length - 2),
                "\"(?<k>displayName|host|port|season)\"\\s*:\\s*(?:\"(?<sv>(?:\\\\.|[^\"])*)\"|(?<nv>[0-9]+))|(?<bad>\"[^\"]+\"\\s*:)");

            var reconstructed = 0;
            foreach (Match m in matches)
            {
                if (m.Groups["bad"].Success)
                {
                    error = "unexpected-field";
                    return false;
                }

                var key = m.Groups["k"].Value;
                if (fields.ContainsKey(key))
                {
                    error = "duplicate-field";
                    return false;
                }

                reconstructed++;
                if (m.Groups["sv"].Success)
                {
                    fields[key] = UnescapeJsonString(m.Groups["sv"].Value);
                }
                else
                {
                    fields[key] = m.Groups["nv"].Value;
                }
            }

            if (reconstructed == 0 || !fields.TryGetValue("displayName", out var displayName)
                || !fields.TryGetValue("host", out var host)
                || !fields.TryGetValue("port", out var portText))
            {
                error = "missing-required-field";
                return false;
            }

            displayName = displayName.Trim();
            if (displayName.Length < 1 || displayName.Length > 48 || ContainsControlChar(displayName))
            {
                error = "invalid-display-name";
                return false;
            }

            host = host.Trim();
            if (!HostRegex.IsMatch(host) || host.Contains("..") || host.Contains("/") || host.Contains("\\"))
            {
                error = "invalid-host";
                return false;
            }

            if (!int.TryParse(portText, out var port) || port < 1 || port > 65535)
            {
                error = "invalid-port";
                return false;
            }

            string? season = null;
            if (fields.TryGetValue("season", out var rawSeason) && !string.IsNullOrWhiteSpace(rawSeason))
            {
                rawSeason = rawSeason.Trim().ToLowerInvariant();
                if (!AllowedSeasons.Contains(rawSeason))
                {
                    error = "invalid-season";
                    return false;
                }

                season = rawSeason;
            }

            profile = new HostStartProfile(displayName, host, port, season);
            return true;
        }

        private static bool ContainsControlChar(string value)
        {
            foreach (var ch in value)
            {
                if (ch < 0x20 || ch == 0x7F)
                {
                    return true;
                }
            }

            return false;
        }

        private static void AppendJsonString(StringBuilder sb, string value)
        {
            sb.Append('"');
            foreach (var ch in value)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(ch); break;
                }
            }

            sb.Append('"');
        }

        private static string UnescapeJsonString(string raw)
        {
            var sb = new StringBuilder(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\\' && i + 1 < raw.Length)
                {
                    var next = raw[++i];
                    switch (next)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u' when i + 4 < raw.Length:
                            var hex = raw.Substring(i + 1, 4);
                            if (int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var code))
                            {
                                sb.Append((char)code);
                                i += 4;
                            }
                            else
                            {
                                sb.Append('u').Append(hex);
                                i += 4;
                            }

                            break;
                        default: sb.Append(next); break;
                    }
                }
                else
                {
                    sb.Append(raw[i]);
                }
            }

            return sb.ToString();
        }
    }

    /// <summary>
    /// Verifies <c>HNMO.exe</c> against our Ed25519-signed manifest using BouncyCastle (fail closed).
    /// Does not rely on Windows Authenticode certificates.
    /// </summary>
    public static class OfficialLauncherVerifier
    {
        /// <summary>
        /// Verifies that <paramref name="manifestBytes"/> is signed with <paramref name="publicKeyPem"/>
        /// and that the SHA-256 hex digest of <paramref name="launcherExeBytes"/> appears in the signed manifest.
        /// </summary>
        public static bool VerifyLauncherBytes(
            byte[] launcherExeBytes,
            byte[] manifestBytes,
            byte[] signatureBytes,
            string publicKeyPem,
            out string error)
        {
            error = string.Empty;
            if (launcherExeBytes == null || launcherExeBytes.Length == 0)
            {
                error = "missing-launcher";
                return false;
            }

            if (manifestBytes == null || manifestBytes.Length == 0 || signatureBytes == null || signatureBytes.Length != 64)
            {
                error = "invalid-manifest-signature";
                return false;
            }

            try
            {
                Ed25519PublicKeyParameters? pubKey;
                using (var sr = new StringReader(publicKeyPem))
                {
                    var pemReader = new PemReader(sr);
                    pubKey = pemReader.ReadObject() as Ed25519PublicKeyParameters;
                }

                if (pubKey == null)
                {
                    error = "invalid-public-key";
                    return false;
                }

                var verifier = new Ed25519Signer();
                verifier.Init(false, pubKey);
                verifier.BlockUpdate(manifestBytes, 0, manifestBytes.Length);
                if (!verifier.VerifySignature(signatureBytes))
                {
                    error = "signature-mismatch";
                    return false;
                }

                string shaHex;
                using (var sha = SHA256.Create())
                {
                    var hash = sha.ComputeHash(launcherExeBytes);
                    shaHex = BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
                }

                var manifestText = Encoding.UTF8.GetString(manifestBytes);
                if (manifestText.IndexOf(shaHex, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    error = "launcher-hash-mismatch";
                    return false;
                }

                return true;
            }
            catch (Exception)
            {
                error = "verification-error";
                return false;
            }
        }
    }
}
