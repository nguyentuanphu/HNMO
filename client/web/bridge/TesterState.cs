// Testers for a new release (owner, 23 Dec 2026, i366): the HNMO developer picks linked hosts in the hub's console. Only
// they get a new release before it is released to everyone, and only they see the words "test version". This is what a
// tester's launcher keeps of the hub's last answer: whether it is a tester, which version is a test, and where that
// version's desktop client is (the public download page still has the old one).
using System.Text.Json;
using HNMO.Integrity;

/// <summary>What the hub's last update check said about testing (save/updates/tester.json; missing = no tester).</summary>
/// <param name="IsTester">Whether this host tests new releases.</param>
/// <param name="TestVersion">The version that waits for "Release to everyone", or <c>null</c>.</param>
/// <param name="ClientUrl">Where that version's desktop client is, or <c>null</c>.</param>
internal sealed record TesterState(bool IsTester, string? TestVersion, string? ClientUrl)
{
    /// <summary>The file, inside save/updates (left out of save backups).</summary>
    public const string FileName = "tester.json";

    /// <summary>Reads the kept answer.</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <returns>The answer, or <c>null</c> when this host is no tester.</returns>
    public static TesterState? Read(string saveDir)
    {
        try
        {
            var file = PathOf(saveDir);
            return File.Exists(file) && JsonSerializer.Deserialize<TesterState>(File.ReadAllBytes(file)) is { IsTester: true } state ? state : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Keeps an answer; <c>null</c> = this host is no tester (any more).</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="state">The answer.</param>
    public static void Write(string saveDir, TesterState? state)
    {
        if (Read(saveDir) == state)
        {
            return;
        }

        try
        {
            var file = PathOf(saveDir);
            if (state is null)
            {
                File.Delete(file);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = $"{file}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(state));
            File.Move(temp, file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // only shown: the next update check says it again
        }
    }

    /// <summary>Reads the hub's answer to an update check.</summary>
    /// <param name="root">The answer.</param>
    /// <returns>The state, or <c>null</c> for a host that is no tester.</returns>
    public static TesterState? FromAnswer(JsonElement root)
    {
        bool Flag(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        var test = Flag("testVersion");
        if (!test && !Flag("tester"))
        {
            return null;
        }

        var version = test && root.TryGetProperty("manifestVersion", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        string? client = null;
        if (version is not null
            && root.TryGetProperty("testClient", out var links) && links.ValueKind == JsonValueKind.Object
            && links.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String
            && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var uri) && ClientDownloadPage.IsAllowedClientDownloadUri(uri))
        {
            client = uri.ToString();
        }

        return new TesterState(true, version, client);
    }

    /// <summary>The desktop client that belongs to a running test version.</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="currentVersion">The version this HNMO runs.</param>
    /// <returns>The address, or <c>null</c>: the public client.</returns>
    public static string? ClientUrlFor(string saveDir, string? currentVersion) =>
        Read(saveDir) is { ClientUrl: { } url } state && state.TestVersion == currentVersion ? url : null;

    /// <summary>The receipt that proves this host's link to the hub, as the update check sends it.</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <returns>The receipt, or <c>null</c> when this host isn't linked.</returns>
    public static object? ReceiptOf(string saveDir) =>
        HostAccountLinkStore.TryReadCurrentLink(Path.Combine(saveDir, "developer-hub.json")) is { Payload.Length: > 0, Signature.Length: > 0 } link
            ? new { payload = link.Payload, signature = link.Signature, keyId = link.KeyId }
            : null;

    /// <summary>
    /// The newest version for this host: a tester's comes from the hub while a test version waits; everyone else's (and a
    /// tester's between two tests) is the public latest file. While the hub gives a tester no usable answer nothing is
    /// decided: the public file names an older version, which would drop a planned test version as withdrawn. The file
    /// may also follow later than the hub when a test version is released to everyone, so the newer of the two counts.
    /// </summary>
    /// <param name="updater">The updater.</param>
    /// <param name="readPublic">Reads the public latest file.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>The release or the problem.</returns>
    public static async Task<(LatestRelease? Release, string? Problem)> ReadLatestAsync(HnmoUpdater updater, Func<CancellationToken, Task<(LatestRelease? Release, string? Problem)>> readPublic, CancellationToken cancellationToken)
    {
        if (!updater.IsLinked)
        {
            updater.Tester = null;
            return await readPublic(cancellationToken).ConfigureAwait(false);
        }

        var status = await updater.StatusAsync(true, cancellationToken).ConfigureAwait(false);
        if (updater.Tester is not null)
        {
            if (status.TestVersion && status.Latest is { } version)
            {
                return (new LatestRelease(version, string.Empty, status.Notes ?? string.Empty, status.Notes ?? string.Empty, IsTest: true), null);
            }

            if (updater.LastCheck is { Kind: "unreachable" or "invalid" or "refused" or "paused" } check)
            {
                return (null, $"the update check for testers gave no answer ({check.Detail})");
            }

            var read = await readPublic(cancellationToken).ConfigureAwait(false);
            return status is { Available: true, Latest: { } offered } && (read.Release is null || HnmoUpdater.IsNewer(offered, read.Release.Version))
                ? (new LatestRelease(offered, string.Empty, status.Notes ?? string.Empty, status.Notes ?? string.Empty), null)
                : read;
        }

        return await readPublic(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asks the hub whether a linked host was picked as a tester. An unlinked host never asks.</summary>
    /// <param name="updater">The updater.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>Whether it is a tester.</returns>
    public static async Task<bool> AskAsync(HnmoUpdater updater, CancellationToken cancellationToken)
    {
        if (!updater.IsLinked)
        {
            return false;
        }

        await updater.StatusAsync(true, cancellationToken).ConfigureAwait(false);
        return updater.Tester is not null;
    }

    private static string PathOf(string saveDir) => Path.Combine(saveDir, "updates", FileName);
}
