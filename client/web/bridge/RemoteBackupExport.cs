// <copyright file="RemoteBackupExport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Security.Cryptography;
using HNMO.Interfaces;
using HNMO.Web;

/// <summary>Sends a backup to a paired device, encrypted for the host's recovery key (<see cref="RemoteBackup"/>).</summary>
internal static class RemoteBackupExport
{
    private const string TempPrefix = "remote-backup-export-";

    /// <summary>A backup which is not older than this is sent as it is, instead of making one more.</summary>
    private static readonly TimeSpan FreshFor = TimeSpan.FromHours(1);

    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>Makes the file and sends it.</summary>
    /// <param name="ctx">The request.</param>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="refusal">Tells why no backup can be made now; <see langword="null"/>, if one can.</param>
    /// <param name="makeBackup">Makes a backup of now.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The answer.</returns>
    public static async Task<IResult> SendAsync(HttpContext ctx, string saveDir, Func<IResult?> refusal, Func<CancellationToken, Task<BackupInfo>> makeBackup, ILogger logger)
    {
        if (!await OneAtATime.WaitAsync(0).ConfigureAwait(false))
        {
            return Busy();
        }

        var temp = Path.Combine(saveDir, $"{TempPrefix}{Guid.NewGuid():N}.tmp");
        var handedOff = false;
        try
        {
            if (refusal() is { } refused)
            {
                return refused;
            }

            // Left by a program which ended while it sent one.
            foreach (var old in Directory.EnumerateFiles(saveDir, TempPrefix + "*.tmp"))
            {
                ControlEndpoints.TryDeleteFile(old);
            }

            var backup = FindFresh(saveDir);
            if (backup is null)
            {
                if (!ControlOperations.TryBeginBackup(out var lease))
                {
                    return Busy();
                }

                using (lease)
                {
                    backup = await makeBackup(ctx.RequestAborted).ConfigureAwait(false);
                }
            }

            if (!backup.HasDatabaseDump)
            {
                return ControlV2Endpoints.BuildErrorResult(
                    StatusCodes.Status503ServiceUnavailable,
                    "backup_without_players",
                    "The players' data could not be read, so no backup was sent. Check that HNMO runs.",
                    "Chưa đọc được dữ liệu người chơi nên chưa gửi bản sao lưu. Hãy kiểm tra HNMO có đang chạy không.");
            }

            var source = Path.Combine(saveDir, "backups", backup.FileName);
            var createdUtc = File.GetLastWriteTimeUtc(source);
            var state = RemoteBackup.GetOrCreateKey(saveDir);
            await Task.Run(() => WriteEncrypted(source, temp, state.RecoveryKey), ctx.RequestAborted).ConfigureAwait(false);

            var file = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 128 * 1024, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            try
            {
                var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ctx.RequestAborted).ConfigureAwait(false));
                file.Position = 0;
                ctx.Response.Headers["x-backup-filename"] = "hnmo-backup.enc";
                ctx.Response.Headers["x-backup-sha256"] = hash;
                ctx.Response.Headers["x-backup-size-bytes"] = file.Length.ToString(CultureInfo.InvariantCulture);
                ctx.Response.Headers["x-backup-created-utc"] = createdUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                ctx.Response.Headers["x-backup-key-id"] = RemoteBackup.GetKeyId(state.RecoveryKey);
                var releasingStream = new GateReleasingStream(file, OneAtATime);
                handedOff = true;
                return Results.Stream(releasingStream, "application/octet-stream");
            }
            catch
            {
                await file.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            ControlEndpoints.TryDeleteFile(temp);
            return ControlV2Endpoints.BuildErrorResult(StatusCodes.Status499ClientClosedRequest, "operation_failed", "Backup was cancelled.", "Đã hủy sao lưu.");
        }
        catch (Exception ex)
        {
            ControlEndpoints.TryDeleteFile(temp);
            logger.LogError(ex, "The encrypted backup for a paired device could not be made.");
            return ControlV2Endpoints.BuildErrorResult(StatusCodes.Status500InternalServerError, "backup_failed", "Backup failed.", "Sao lưu thất bại.");
        }
        finally
        {
            if (!handedOff)
            {
                OneAtATime.Release();
            }
        }
    }

    /// <summary>Reads which key the backups for other computers have. The key itself isn't told.</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The id, and whether the host wrote the key down; <see langword="null"/>, if it can't be read now.</returns>
    public static (string Id, bool IsSaved)? TryReadKey(string saveDir, ILogger logger)
    {
        try
        {
            var state = RemoteBackup.GetOrCreateKey(saveDir);
            return (RemoteBackup.GetKeyId(state.RecoveryKey), state.IsSaved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or CryptographicException)
        {
            logger.LogWarning(ex, "The recovery key of the backups on other computers can't be read.");
            return null;
        }
    }

    private static IResult Busy() => ControlV2Endpoints.BuildErrorResult(
        StatusCodes.Status409Conflict,
        "backup_in_progress",
        "Another backup is already in progress.",
        "Đang có một tiến trình sao lưu khác.");

    private sealed class GateReleasingStream(Stream inner, SemaphoreSlim gate) : Stream
    {
        private int _released;

        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            try
            {
                if (disposing)
                {
                    inner.Dispose();
                }
            }
            finally
            {
                if (Interlocked.Exchange(ref this._released, 1) == 0)
                {
                    gate.Release();
                }

                base.Dispose(disposing);
            }
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                await inner.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                if (Interlocked.Exchange(ref this._released, 1) == 0)
                {
                    gate.Release();
                }

                await base.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static BackupInfo? FindFresh(string saveDir)
        => ControlOperations.ListBackups(saveDir)
            .Where(b => b.HasDatabaseDump)
            .Select(b => (Backup: b, Age: DateTime.UtcNow - File.GetLastWriteTimeUtc(Path.Combine(saveDir, "backups", b.FileName))))
            .Where(b => b.Age >= TimeSpan.Zero && b.Age <= FreshFor)
            .OrderBy(b => b.Age)
            .Select(b => b.Backup)
            .FirstOrDefault();

    private static void WriteEncrypted(string source, string target, string recoveryKey)
    {
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        if (!BackupCrypto.IsEncryptedFile(source))
        {
            using var input = File.OpenRead(source);
            RemoteBackup.Encrypt(input, output, recoveryKey);
            return;
        }

        var computerKey = BackupCrypto.TryResolveKey() ?? throw new CryptographicException("The key of this computer's backups is missing.");
        byte[]? plain = null;
        try
        {
            plain = BackupCrypto.Decrypt(File.ReadAllBytes(source), computerKey, BackupCrypto.BackupZipContext);
            using var input = new MemoryStream(plain, writable: false);
            RemoteBackup.Encrypt(input, output, recoveryKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(computerKey);
            CryptographicOperations.ZeroMemory(plain);
        }
    }
}
