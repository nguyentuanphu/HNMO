using HNMO.Web;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Keeps the reports of a payment service (Casso, SePay) which arrive while the admin panel can't take them, e.g. while
/// the worlds move to their own databases, and hands them over as soon as it can. The service is asked to send its
/// report again as well; the server counts each transfer once.
/// </summary>
internal sealed class TopUpReportKeeper(string folder, HttpClient client, Func<string> resolveBaseUrl, ILogger logger) : BackgroundService
{
    internal const string FolderName = "topup-reports";
    private const int MaximumReports = 1000;
    private static readonly string[] SecretHeaders = ["secure-token", "Authorization"];
    private readonly Lock _lock = new();

    internal static bool IsReport(string action) => action is "casso" or "sepay";

    /// <summary>Whether the panel's answer means that it couldn't look at the report at all.</summary>
    internal static bool IsUndelivered(int statusCode) => statusCode is >= 500 or StatusCodes.Status404NotFound or StatusCodes.Status408RequestTimeout or StatusCodes.Status429TooManyRequests;

    /// <summary>Keeps a report until it's delivered; the same report sent again is kept once.</summary>
    /// <param name="action">casso or sepay.</param>
    /// <param name="body">The body.</param>
    /// <param name="headers">The request's headers.</param>
    /// <returns><c>false</c>, when it wasn't kept.</returns>
    public bool Keep(string action, string body, IHeaderDictionary headers)
    {
        var secrets = SecretHeaders.Where(h => !string.IsNullOrWhiteSpace(headers[h].ToString())).ToList();
        if (!IsReport(action) || secrets.Count == 0)
        {
            // Without its key the panel refuses it anyway.
            return false;
        }

        var report = new JsonObject { ["action"] = action, ["body"] = body, ["receivedUtc"] = DateTime.UtcNow.ToString("O") };
        foreach (var header in secrets)
        {
            report[header] = headers[header].ToString();
        }

        var key = string.Join('\n', secrets.Select(h => headers[h].ToString()).Prepend(body).Prepend(action));
        var path = Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".json");
        try
        {
            lock (this._lock)
            {
                Directory.CreateDirectory(folder);
                OwnerOnlyPermissions.RestrictDirectory(folder);
                if (File.Exists(path))
                {
                    return true;
                }

                if (Directory.EnumerateFiles(folder, "*.json").Count() >= MaximumReports)
                {
                    logger.LogError("A payment report couldn't be kept: {Count} are waiting already.", MaximumReports);
                    return false;
                }

                var temporary = path + ".tmp";
                File.WriteAllText(temporary, report.ToJsonString());
                OwnerOnlyPermissions.RestrictFile(temporary);
                File.Move(temporary, path, overwrite: true);
            }

            logger.LogWarning("The admin panel can't take a payment report ({Service}) now; it's kept and handed over later.", action);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "A payment report couldn't be kept; the service has to send it again.");
            return false;
        }
    }

    /// <summary>Hands the kept reports over, the oldest first.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of reports which are still waiting.</returns>
    public async Task<int> DeliverAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var files = new DirectoryInfo(folder).GetFiles("*.json").OrderBy(f => f.LastWriteTimeUtc).ToList();
        for (var i = 0; i < files.Count; i++)
        {
            string action;
            using var request = new HttpRequestMessage { Method = HttpMethod.Post };
            try
            {
                var report = JsonNode.Parse(await File.ReadAllTextAsync(files[i].FullName, cancellationToken).ConfigureAwait(false))!.AsObject();
                action = report["action"]!.GetValue<string>();
                request.RequestUri = new Uri($"{resolveBaseUrl().TrimEnd('/')}/api/topup/{action}");
                request.Content = new StringContent(report["body"]!.GetValue<string>(), Encoding.UTF8, "application/json");
                foreach (var header in SecretHeaders)
                {
                    if (report[header]?.GetValue<string>() is { } value)
                    {
                        request.Headers.TryAddWithoutValidation(header, value);
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or NullReferenceException)
            {
                logger.LogError(ex, "The kept payment report {File} can't be read; it stays there.", files[i].Name);
                files[i].MoveTo(files[i].FullName + ".unreadable", overwrite: true);
                continue;
            }

            try
            {
                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (IsUndelivered((int)response.StatusCode))
                {
                    return files.Count - i;
                }

                logger.LogInformation("A kept payment report ({Service}) was handed over; the admin panel answered {Status}.", action, (int)response.StatusCode);
                files[i].Delete();
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return files.Count - i;
            }
        }

        return 0;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await this.DeliverAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "The kept payment reports couldn't be handed over; trying again.");
            }
        }
    }
}
