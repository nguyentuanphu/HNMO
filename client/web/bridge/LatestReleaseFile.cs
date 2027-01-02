// The static "latest" file of the host update flow (owner, 12 Dec 2026): latest.json and latest.json.sig at the root of
// the public download storage (Cloudflare R2, https://download.hnmo.au), written by the release tooling
// (tools/write-latest-file.py, tools/hnmo/publish-latest-file.sh) next to releases/<version>/manifest.json. Reading it
// costs no hub function call. It only says that a version exists; the install still asks the hub's update-check with
// the licence.
//
// latest.json (UTF-8 JSON object):
//   {"schemaVersion":1, "artifactType":"hnmo-latest", "channel":"official", "version":"1.0.6",
//    "releaseDate":"2026-12-14", "notes":{"en":"...", "vi":"..."}}
// latest.json.sig: the same detached signature format as manifest.json.sig (schemaVersion 1, Ed25519, keyId, base64),
// made with the release key and checked with the keys built into this program (UpdateTrust), but over
// "HNMO-LATEST-V1\n" + the exact bytes of latest.json (the hub's kind "latest"; package-signing.py LATEST_SIGN_DOMAIN).
// The stored file stays plain JSON. The prefix keeps the kinds apart: the signature of a latest file never verifies as
// an update manifest or an integrity list (both signed without a prefix), and theirs never verifies as a latest file.
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

/// <summary>A checked latest file.</summary>
/// <param name="Version">The newest version.</param>
/// <param name="ReleaseDate">Its release date (yyyy-MM-dd).</param>
/// <param name="NotesEn">Short English notes.</param>
/// <param name="NotesVi">Short Vietnamese notes.</param>
internal sealed record LatestRelease(string Version, string ReleaseDate, string NotesEn, string NotesVi, bool TestVersion = false);

/// <summary>Reads and checks the latest file.</summary>
internal static class LatestReleaseFile
{
    /// <summary>The file name on the storage.</summary>
    public const string FileName = "latest.json";

    /// <summary>The artifact type of a latest file.</summary>
    public const string ArtifactType = "hnmo-latest";

    /// <summary>The default address of the latest file.</summary>
    public const string DefaultUrl = "https://download.hnmo.au/latest.json";

    /// <summary>
    /// The environment variable for the host: "off" (or "none") turns the weekly check off. Another address is taken only
    /// by a Debug build (tests); a Release build ignores any other value and reads the default address.
    /// </summary>
    public const string UrlVariableName = "HNMO_LATEST_URL";

    /// <summary>What the signature covers before the bytes of latest.json (the hub's kind "latest").</summary>
    public const string SignDomain = "HNMO-LATEST-V1\n";

    /// <summary>The start of the problem text of a signature that doesn't verify (read again sooner: see the planner).</summary>
    public const string SignatureProblemPrefix = "the latest file's signature: ";

    /// <summary>The largest latest file or signature read (bytes).</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>The longest notes kept (characters per language).</summary>
    public const int MaxNotesLength = 2000;

    /// <summary>
    /// Gets the address of the latest file: <c>HNMO_LATEST_URL</c> when set ("off" or "none": no check), else the default,
    /// unless the developer hub is turned off (<c>HNMO_DEVELOPER_HUB=off</c>, as on test machines): then no check either.
    /// </summary>
    public static string Url
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable(UrlVariableName);
            if (configured is not null)
            {
                var trimmed = configured.Trim();
                if (trimmed.Equals("off", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    return string.Empty;
                }
#if DEBUG
                if (trimmed.Length > 0)
                {
                    return trimmed;
                }
#endif
            }

            return HNMO.Interfaces.DeveloperHubAddress.Url.Length == 0 ? string.Empty : DefaultUrl;
        }
    }

    /// <summary>Checks a latest file: its signature with the trusted keys, then its content.</summary>
    /// <param name="bytes">The exact bytes of latest.json.</param>
    /// <param name="signatureFile">The bytes of latest.json.sig.</param>
    /// <param name="trust">The trusted keys.</param>
    /// <param name="problem">Why it was refused.</param>
    /// <returns>The release, or <c>null</c>.</returns>
    public static LatestRelease? Check(byte[] bytes, byte[]? signatureFile, UpdateTrust trust, out string? problem)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
        {
            problem = "the latest file is empty or too large";
            return null;
        }

        problem = trust.CheckSignature(SignedBytes(bytes), signatureFile);
        if (problem is not null)
        {
            problem = SignatureProblemPrefix + problem;
            return null;
        }

        return Parse(bytes, out problem);
    }

    /// <summary>The bytes the signature of a latest file covers: <see cref="SignDomain"/> (UTF-8) + the file's bytes.</summary>
    /// <param name="bytes">The exact bytes of latest.json.</param>
    /// <returns>The signed bytes.</returns>
    public static byte[] SignedBytes(byte[] bytes)
    {
        var domain = System.Text.Encoding.UTF8.GetBytes(SignDomain);
        var signed = new byte[domain.Length + bytes.Length];
        domain.CopyTo(signed, 0);
        bytes.CopyTo(signed, domain.Length);
        return signed;
    }

    /// <summary>Reads the content of a latest file whose signature was checked.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="problem">Why it was refused.</param>
    /// <returns>The release, or <c>null</c>.</returns>
    public static LatestRelease? Parse(byte[] bytes, out string? problem)
    {
        problem = null;
        try
        {
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                problem = "the latest file is not a JSON object";
                return null;
            }

            string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (!root.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var schemaVersion) || schemaVersion != 1)
            {
                problem = "the latest file has an unknown schemaVersion";
                return null;
            }

            if (Text(root, "artifactType") != ArtifactType || root.TryGetProperty("files", out _))
            {
                problem = "the file is not a latest file (artifactType)";
                return null;
            }

            if (Text(root, "channel") != "official")
            {
                problem = "the latest file is not for the official channel";
                return null;
            }

            var version = Text(root, "version");
            if (version is null || !System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d{1,4}\.\d{1,4}\.\d{1,4}$") || !Version.TryParse(version, out _))
            {
                problem = "the latest file names no valid version";
                return null;
            }

            var date = Text(root, "releaseDate");
            if (date is null || !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                problem = "the latest file has no valid releaseDate";
                return null;
            }

            string en = string.Empty, vi = string.Empty;
            if (root.TryGetProperty("notes", out var notes))
            {
                if (notes.ValueKind != JsonValueKind.Object)
                {
                    problem = "the latest file's notes are not an object";
                    return null;
                }

                en = Clip(Text(notes, "en"));
                vi = Clip(Text(notes, "vi"));
            }

            return new LatestRelease(version, date, en, vi);
        }
        catch (JsonException)
        {
            problem = "the latest file is not valid JSON";
            return null;
        }
    }

    /// <summary>
    /// Reads latest.json and latest.json.sig from the storage and checks them. Offline, a 404, a file that is too large,
    /// not JSON or badly signed: a problem text, never an exception (the check is quiet).
    /// </summary>
    /// <param name="http">The HTTP client.</param>
    /// <param name="url">The address of latest.json.</param>
    /// <param name="trust">The trusted keys.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>The release or the problem.</returns>
    public static async Task<(LatestRelease? Release, string? Problem)> FetchAsync(HttpClient http, string url, UpdateTrust trust, CancellationToken cancellationToken)
    {
        if (!HnmoUpdater.IsAllowedDownloadBase(url))
        {
            return (null, "the latest file's address is not HTTPS");
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var (bytes, status) = await ReadAsync(http, url, timeout.Token).ConfigureAwait(false);
            if (bytes is null)
            {
                return (null, status == HttpStatusCode.NotFound ? "no latest file is published (404)" : $"the latest file answered HTTP {(int)status}");
            }

            var (signature, sigStatus) = await ReadAsync(http, url + ".sig", timeout.Token).ConfigureAwait(false);
            if (signature is null)
            {
                return (null, sigStatus == HttpStatusCode.NotFound ? "the latest file has no signature (404)" : $"the latest file's signature answered HTTP {(int)sigStatus}");
            }

            var release = Check(bytes, signature, trust, out var problem);
            return (release, problem);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidDataException)
        {
            return (null, $"the latest file can't be read ({ex.Message})");
        }
    }

    private static async Task<(byte[]? Bytes, HttpStatusCode Status)> ReadAsync(HttpClient http, string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("HNMO-Launcher");
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return (null, response.StatusCode);
        }

        if (response.Content.Headers.ContentLength is > MaxBytes)
        {
            throw new InvalidDataException("the latest file is too large");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > MaxBytes)
            {
                throw new InvalidDataException("the latest file is too large");
            }

            memory.Write(buffer, 0, read);
        }

        return (memory.ToArray(), response.StatusCode);
    }

    private static string Clip(string? text)
    {
        var value = (text ?? string.Empty).Trim();
        return value.Length <= MaxNotesLength ? value : value[..MaxNotesLength];
    }

    /// <summary>
    /// Asks the Hub's <c>POST /api/update-check</c> for a waiting trial release (linked tester hosts only),
    /// returning a verified <see cref="LatestRelease"/> with <see cref="LatestRelease.TestVersion"/> when one is
    /// offered, <c>(null, problem, true)</c> when a signed trial offer fails verification, <c>(null, null, true)</c>
    /// when the Hub answered with no trial, or <c>(null, null, false)</c> when the Hub did not answer.
    /// </summary>
    public static async Task<(LatestRelease? Release, string? Problem, bool HubAnswered)> FetchTrialAsync(
        HttpClient http,
        string updateCheckUrl,
        object requestBody,
        UpdateTrust trust,
        string currentVersion,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(updateCheckUrl))
        {
            return (null, null, false);
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await http.PostAsJsonAsync(updateCheckUrl, requestBody, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return (null, null, false);
            }

            var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            var release = ParseTrialRelease(json, trust, currentVersion, out var problem);
            return (release, problem, true);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return (null, null, false);
        }
    }

    /// <summary>
    /// Parses and verifies a <c>POST /api/update-check</c> response when <c>testVersion: true</c> is set,
    /// requiring a valid trusted signature on <c>signedManifest</c> + <c>manifestSignature</c>.
    /// </summary>
    public static LatestRelease? ParseTrialRelease(string json, UpdateTrust trust, string currentVersion, out string? problem)
    {
        problem = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!root.TryGetProperty("testVersion", out var tv) || tv.ValueKind != JsonValueKind.True)
            {
                return null;
            }

            string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var manifestVersion = Text("manifestVersion")?.Trim();
            if (string.IsNullOrWhiteSpace(manifestVersion))
            {
                problem = "the trial release names no version";
                return null;
            }

            var signedText = Text("signedManifest");
            var signatureText = Text("manifestSignature");
            if (string.IsNullOrWhiteSpace(signedText) || string.IsNullOrWhiteSpace(signatureText))
            {
                problem = SignatureProblemPrefix + "the trial release is not signed";
                return null;
            }

            byte[] manifestBytes;
            byte[] signatureBytes;
            try
            {
                manifestBytes = Convert.FromBase64String(signedText);
                signatureBytes = Convert.FromBase64String(signatureText);
            }
            catch (FormatException)
            {
                problem = SignatureProblemPrefix + "the trial manifest can't be read";
                return null;
            }

            var sigProblem = trust.CheckSignature(manifestBytes, signatureBytes);
            if (sigProblem is not null)
            {
                problem = SignatureProblemPrefix + sigProblem;
                return null;
            }

            var parsed = ParsedManifest.TryParse(manifestBytes, out var manifestProblem);
            if (parsed is null)
            {
                problem = SignatureProblemPrefix + (manifestProblem ?? "the trial manifest is invalid");
                return null;
            }

            if (!string.Equals(parsed.Version, manifestVersion, StringComparison.Ordinal))
            {
                problem = SignatureProblemPrefix + $"the hub offers {manifestVersion} but the signed manifest is for {parsed.Version}";
                return null;
            }

            if (!HnmoUpdater.IsNewer(parsed.Version, currentVersion))
            {
                return null;
            }

            var notes = Clip(Text("notes"));
            return new LatestRelease(parsed.Version, string.Empty, notes, notes, TestVersion: true);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
