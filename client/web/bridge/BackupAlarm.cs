using HNMO.Interfaces;
using System.Text.Json;

/// <summary>A backup which left out the players' data or didn't come about at all.</summary>
/// <param name="At">When it failed first.</param>
/// <param name="Automatic">Whether HNMO made it by itself, so that nobody saw it fail.</param>
internal sealed record BackupFailure(DateTimeOffset At, bool Automatic);

/// <summary>
/// Remembers a failed backup until one works again, so that the host window can tell the host. It stays in save/logs, which no
/// backup holds: a restore never brings an old failure back.
/// </summary>
internal static class BackupAlarm
{
    /// <summary>
    /// Notes a failure. One which goes on is told once a day, not at each try. A note which can't be read or written never
    /// breaks the backup it is about.
    /// </summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="automatic">Whether HNMO made the backup by itself.</param>
    /// <param name="now">The time of the failure.</param>
    public static void Failed(string saveDir, bool automatic, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        if (Read(saveDir) is { } known && known.Automatic == automatic && Day(known.At) == Day(at))
        {
            return;
        }

        try
        {
            var path = PathFor(saveDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new BackupFailure(at, automatic), BridgeJsonContext.Default.BackupFailure));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A full disk can be why the backup failed. The log names the failure in any case.
        }
    }

    /// <summary>Notes a backup with the players' data.</summary>
    /// <param name="saveDir">The save folder.</param>
    public static void Worked(string saveDir)
    {
        try
        {
            File.Delete(PathFor(saveDir));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Gone with the next backup.
        }
    }

    /// <summary>Reads the failure which no working backup has followed yet.</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <returns>The failure, or <c>null</c>.</returns>
    public static BackupFailure? Read(string saveDir)
    {
        try
        {
            var path = PathFor(saveDir);
            return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), BridgeJsonContext.Default.BackupFailure) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static string PathFor(string saveDir) => Path.Combine(saveDir, "logs", "backup-failure.json");

    private static string Day(DateTimeOffset time) => ControlOperations.FormatSydneyTime(time)[..10];
}
