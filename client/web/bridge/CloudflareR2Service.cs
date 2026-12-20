// <copyright file="CloudflareR2Service.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// S3-compatible AWS SigV4 client for Host's own Cloudflare R2 bucket: validates credentials,
/// configures GET/HEAD CORS for the host's domain, and uploads bulk web game assets with a
/// versioned manifest (<c>_hnmo/r2-manifest.json</c>) so large files bypass the tunnel.
/// </summary>
internal static class CloudflareR2Service
{
    private static readonly string[] BulkAssetExtensions =
    [
        ".pak", ".wasm", ".data", ".zip", ".ktx2", ".glb", ".bmd", ".ozj", ".ozt", ".ozb", ".tga", ".png", ".webp", ".ogg", ".mp3", ".wav",
    ];

    public sealed record R2TestResult(
        bool Ok,
        bool CorsConfigured,
        string? ProbeUrl,
        string MessageEn,
        string MessageVi);

    public sealed record R2UploadResult(
        bool Ok,
        int UploadedCount,
        int SkippedCount,
        long UploadedBytes,
        string? ManifestUrl,
        string MessageEn,
        string MessageVi);

    public static string ResolveEffectiveEndpoint(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!string.IsNullOrWhiteSpace(settings.R2S3Endpoint))
        {
            return HostSettings.NormalizePublicDomainUrl(settings.R2S3Endpoint);
        }

        var acct = settings.R2AccountId?.Trim() ?? string.Empty;
        return acct.Length > 0 && HostSettingsValidator.IsValidR2AccountOrKey(acct, 64)
            ? $"https://{acct}.r2.cloudflarestorage.com"
            : string.Empty;
    }

    public static string BuildCorsConfigurationXml(string? publicDomainUrl)
    {
        var origin = HostSettings.NormalizePublicDomainUrl(publicDomainUrl);
        var sb = new StringBuilder();
        sb.Append("<CORSConfiguration><CORSRule>");
        if (origin.Length > 0)
        {
            sb.Append("<AllowedOrigin>").Append(System.Security.SecurityElement.Escape(origin)).Append("</AllowedOrigin>");
        }
        else
        {
            sb.Append("<AllowedOrigin>*</AllowedOrigin>");
        }

        sb.Append("<AllowedMethod>GET</AllowedMethod><AllowedMethod>HEAD</AllowedMethod>");
        sb.Append("<AllowedHeader>*</AllowedHeader><MaxAgeSeconds>86400</MaxAgeSeconds>");
        sb.Append("</CORSRule></CORSConfiguration>");
        return sb.ToString();
    }

    public static async Task<R2TestResult> TestConnectionAndCorsAsync(
        HostSettings settings,
        string saveDir,
        CancellationToken cancellationToken,
        Func<HttpMessageHandler>? httpHandlerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!TryValidateCredentials(settings, saveDir, out var endpoint, out var bucket, out var accessKeyId, out var secretKey, out var errEn, out var errVi))
        {
            return new R2TestResult(false, false, null, errEn!, errVi!);
        }

        using var handler = httpHandlerFactory?.Invoke() ?? new HttpClientHandler { AllowAutoRedirect = false };
        using var client = new HttpClient(handler, disposeHandler: httpHandlerFactory is null)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };

        try
        {
            var probePayload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                service = "hnmo-r2-probe",
                checkedAtUtc = DateTimeOffset.UtcNow,
            }));

            using var putReq = BuildSignedRequest(
                HttpMethod.Put,
                endpoint!,
                bucket!,
                "_hnmo/r2-probe.json",
                queryString: string.Empty,
                probePayload,
                "application/json",
                accessKeyId!,
                secretKey!,
                DateTimeOffset.UtcNow);
            using var putResp = await client.SendAsync(putReq, cancellationToken).ConfigureAwait(false);
            if (!putResp.IsSuccessStatusCode)
            {
                return new R2TestResult(
                    false,
                    false,
                    null,
                    $"R2 upload probe failed (HTTP {(int)putResp.StatusCode}). Verify Bucket, S3 Endpoint, Access Key ID, and Secret Access Key.",
                    $"Thử tải tệp lên R2 thất bại (HTTP {(int)putResp.StatusCode}). Kiểm tra Bucket, S3 Endpoint, Access Key ID và Secret Access Key.");
            }

            var corsXml = Encoding.UTF8.GetBytes(BuildCorsConfigurationXml(settings.PublicDomainUrl));
            using var corsReq = BuildSignedRequest(
                HttpMethod.Put,
                endpoint!,
                bucket!,
                string.Empty,
                queryString: "cors=",
                corsXml,
                "application/xml",
                accessKeyId!,
                secretKey!,
                DateTimeOffset.UtcNow);
            using var corsResp = await client.SendAsync(corsReq, cancellationToken).ConfigureAwait(false);
            var corsOk = corsResp.IsSuccessStatusCode;

            var publicBase = HostSettings.NormalizePublicDomainUrl(settings.R2PublicBaseUrl);
            var probeUrl = publicBase.Length > 0 ? $"{publicBase}/_hnmo/r2-probe.json" : null;
            if (probeUrl is not null)
            {
                using var getResp = await client.GetAsync(probeUrl, cancellationToken).ConfigureAwait(false);
                if (!getResp.IsSuccessStatusCode)
                {
                    return new R2TestResult(
                        false,
                        corsOk,
                        probeUrl,
                        $"S3 upload succeeded, but public URL {probeUrl} returned HTTP {(int)getResp.StatusCode}. Enable R2 Public Development URL or custom domain on the bucket.",
                        $"Upload S3 thành công nhưng URL công khai {probeUrl} trả về HTTP {(int)getResp.StatusCode}. Hãy bật Public URL hoặc gắn Custom Domain cho bucket R2.");
                }
            }

            return new R2TestResult(
                true,
                corsOk,
                probeUrl,
                corsOk
                    ? "R2 connection, write test, CORS, and public URL verified."
                    : "R2 write test succeeded (apply CORS GET/HEAD rule in Cloudflare R2 Settings if custom origin is required).",
                corsOk
                    ? "Đã xác minh kết nối R2, tải thử tệp, CORS và URL công khai."
                    : "Đã xác minh ghi tệp lên R2 (kiểm tra thêm quy tắc CORS GET/HEAD trong cài đặt R2 nếu cần).");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return new R2TestResult(
                false,
                false,
                null,
                $"Could not reach R2 endpoint ({ex.Message}). Check Internet connection and S3 endpoint.",
                $"Không kết nối được tới R2 ({ex.Message}). Kiểm tra kết nối Internet và S3 Endpoint.");
        }
    }

    public static async Task<R2UploadResult> UploadBulkAssetsAsync(
        HostSettings settings,
        string saveDir,
        string? dataPath,
        CancellationToken cancellationToken,
        Func<HttpMessageHandler>? httpHandlerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!TryValidateCredentials(settings, saveDir, out var endpoint, out var bucket, out var accessKeyId, out var secretKey, out var errEn, out var errVi))
        {
            return new R2UploadResult(false, 0, 0, 0, null, errEn!, errVi!);
        }

        if (string.IsNullOrWhiteSpace(dataPath) || !Directory.Exists(dataPath))
        {
            return new R2UploadResult(
                false,
                0,
                0,
                0,
                null,
                "Web DataPath folder does not exist on disk yet.",
                "Thư mục DataPath của web client chưa tồn tại trên đĩa.");
        }

        var files = Directory
            .EnumerateFiles(dataPath, "*", SearchOption.AllDirectories)
            .Where(static f => BulkAssetExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .OrderBy(static f => f, StringComparer.OrdinalIgnoreCase)
            .Take(4000)
            .ToList();

        if (files.Count == 0)
        {
            return new R2UploadResult(
                false,
                0,
                0,
                0,
                null,
                "No bulk web game assets were found under DataPath.",
                "Không tìm thấy tệp tài nguyên web game dung lượng lớn nào trong DataPath.");
        }

        using var handler = httpHandlerFactory?.Invoke() ?? new HttpClientHandler { AllowAutoRedirect = false };
        using var client = new HttpClient(handler, disposeHandler: httpHandlerFactory is null)
        {
            Timeout = TimeSpan.FromMinutes(3),
        };

        var uploaded = 0;
        var skipped = 0;
        long totalBytes = 0;
        var manifestEntries = new List<object>(files.Count);

        try
        {
            var dataFull = Path.GetFullPath(dataPath);
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rel = Path.GetRelativePath(dataFull, file).Replace('\\', '/').TrimStart('/');
                if (rel.StartsWith("_hnmo/", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rel, "seasons.json", StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    continue;
                }

                var objectKey = $"data/{rel}";
                var bytes = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
                var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));

                using var headReq = BuildSignedRequest(
                    HttpMethod.Head,
                    endpoint!,
                    bucket!,
                    objectKey,
                    string.Empty,
                    [],
                    "application/octet-stream",
                    accessKeyId!,
                    secretKey!,
                    DateTimeOffset.UtcNow);
                using var headResp = await client.SendAsync(headReq, cancellationToken).ConfigureAwait(false);
                var alreadyMatches = headResp.IsSuccessStatusCode
                    && headResp.Headers.ETag?.Tag is { } etag
                    && string.Equals(etag.Trim('"'), Convert.ToHexStringLower(MD5.HashData(bytes)), StringComparison.OrdinalIgnoreCase);

                if (!alreadyMatches)
                {
                    using var putReq = BuildSignedRequest(
                        HttpMethod.Put,
                        endpoint!,
                        bucket!,
                        objectKey,
                        string.Empty,
                        bytes,
                        ContentTypeForExtension(Path.GetExtension(file)),
                        accessKeyId!,
                        secretKey!,
                        DateTimeOffset.UtcNow);
                    using var putResp = await client.SendAsync(putReq, cancellationToken).ConfigureAwait(false);
                    if (!putResp.IsSuccessStatusCode)
                    {
                        return new R2UploadResult(
                            false,
                            uploaded,
                            skipped,
                            totalBytes,
                            null,
                            $"Failed uploading {objectKey} to R2 (HTTP {(int)putResp.StatusCode}).",
                            $"Tải tệp {objectKey} lên R2 thất bại (HTTP {(int)putResp.StatusCode}).");
                    }

                    uploaded++;
                    totalBytes += bytes.Length;
                }
                else
                {
                    skipped++;
                }

                manifestEntries.Add(new { path = rel, size = bytes.Length, sha256 });
            }

            var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1,
                generatedAtUtc = DateTimeOffset.UtcNow,
                files = manifestEntries,
            });
            using var manifestReq = BuildSignedRequest(
                HttpMethod.Put,
                endpoint!,
                bucket!,
                "_hnmo/r2-manifest.json",
                string.Empty,
                manifestBytes,
                "application/json",
                accessKeyId!,
                secretKey!,
                DateTimeOffset.UtcNow);
            using var manifestResp = await client.SendAsync(manifestReq, cancellationToken).ConfigureAwait(false);
            if (!manifestResp.IsSuccessStatusCode)
            {
                return new R2UploadResult(
                    false,
                    uploaded,
                    skipped,
                    totalBytes,
                    null,
                    $"Uploaded assets, but failed writing _hnmo/r2-manifest.json (HTTP {(int)manifestResp.StatusCode}).",
                    $"Đã tải tệp lên nhưng ghi _hnmo/r2-manifest.json thất bại (HTTP {(int)manifestResp.StatusCode}).");
            }

            var publicBase = HostSettings.NormalizePublicDomainUrl(settings.R2PublicBaseUrl);
            var manifestUrl = publicBase.Length > 0 ? $"{publicBase}/_hnmo/r2-manifest.json" : null;
            return new R2UploadResult(
                true,
                uploaded,
                skipped,
                totalBytes,
                manifestUrl,
                $"Uploaded {uploaded} file(s) ({skipped} unchanged) and updated R2 manifest.",
                $"Đã tải lên {uploaded} tệp (bỏ qua {skipped} tệp không đổi) và cập nhật manifest R2.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return new R2UploadResult(
                false,
                uploaded,
                skipped,
                totalBytes,
                null,
                $"R2 asset upload interrupted ({ex.Message}).",
                $"Quá trình tải tài nguyên lên R2 bị gián đoạn ({ex.Message}).");
        }
    }

    internal static HttpRequestMessage BuildSignedRequest(
        HttpMethod method,
        string endpointOrigin,
        string bucket,
        string objectKey,
        string queryString,
        byte[] payload,
        string contentType,
        string accessKeyId,
        string secretAccessKey,
        DateTimeOffset nowUtc)
    {
        var baseUri = new Uri(endpointOrigin, UriKind.Absolute);
        var encodedKey = string.IsNullOrEmpty(objectKey)
            ? string.Empty
            : "/" + string.Join('/', objectKey.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));
        var canonicalUri = $"/{Uri.EscapeDataString(bucket)}{encodedKey}";
        var fullUrl = string.IsNullOrEmpty(queryString)
            ? $"{baseUri.GetLeftPart(UriPartial.Authority)}{canonicalUri}"
            : $"{baseUri.GetLeftPart(UriPartial.Authority)}{canonicalUri}?{queryString}";

        var amzDate = nowUtc.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = nowUtc.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var payloadHash = Convert.ToHexStringLower(SHA256.HashData(payload));
        var hostHeader = baseUri.IsDefaultPort ? baseUri.Host : $"{baseUri.Host}:{baseUri.Port}";

        var canonicalHeaders = $"host:{hostHeader}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonicalQuery = CanonicalizeQuery(queryString);
        var canonicalRequest = $"{method.Method}\n{canonicalUri}\n{canonicalQuery}\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var credentialScope = $"{dateStamp}/auto/s3/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)))}";

        var kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secretAccessKey), dateStamp);
        var kRegion = HmacSha256(kDate, "auto");
        var kService = HmacSha256(kRegion, "s3");
        var kSigning = HmacSha256(kService, "aws4_request");
        var signature = Convert.ToHexStringLower(HmacSha256(kSigning, stringToSign));

        var request = new HttpRequestMessage(method, fullUrl);
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "AWS4-HMAC-SHA256",
            $"Credential={accessKeyId}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}");
        if (method == HttpMethod.Put)
        {
            request.Content = new ByteArrayContent(payload);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        }

        return request;
    }

    private static bool TryValidateCredentials(
        HostSettings settings,
        string saveDir,
        out string? endpoint,
        out string? bucket,
        out string? accessKeyId,
        out string? secretKey,
        out string? errEn,
        out string? errVi)
    {
        endpoint = ResolveEffectiveEndpoint(settings);
        bucket = settings.R2BucketName?.Trim() ?? string.Empty;
        accessKeyId = settings.R2AccessKeyId?.Trim() ?? string.Empty;
        secretKey = null;
        errEn = null;
        errVi = null;

        if (endpoint.Length == 0
            || !HostSettingsValidator.IsValidR2BucketName(bucket)
            || string.IsNullOrWhiteSpace(bucket)
            || string.IsNullOrWhiteSpace(accessKeyId)
            || !HostSettingsValidator.IsValidR2AccountOrKey(accessKeyId, 128))
        {
            errEn = "Enter R2 Account ID (or S3 Endpoint), Bucket Name, and Access Key ID first.";
            errVi = "Hãy nhập Account ID (hoặc S3 Endpoint), tên Bucket và Access Key ID của R2 trước.";
            return false;
        }

        if (!CloudflareR2SecretStore.TryReadSecret(saveDir, out secretKey) || string.IsNullOrWhiteSpace(secretKey))
        {
            errEn = "Save your Cloudflare R2 Secret Access Key first.";
            errVi = "Hãy lưu Cloudflare R2 Secret Access Key trước.";
            return false;
        }

        return true;
    }

    private static string CanonicalizeQuery(string queryString)
    {
        if (string.IsNullOrWhiteSpace(queryString))
        {
            return string.Empty;
        }

        return string.Join(
            '&',
            queryString
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(static part =>
                {
                    var idx = part.IndexOf('=', StringComparison.Ordinal);
                    return idx < 0
                        ? $"{Uri.EscapeDataString(part)}="
                        : $"{Uri.EscapeDataString(part[..idx])}={Uri.EscapeDataString(part[(idx + 1)..])}";
                })
                .OrderBy(static p => p, StringComparer.Ordinal));
    }

    private static byte[] HmacSha256(byte[] key, string data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }

    private static string ContentTypeForExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".json" => "application/json",
        ".wasm" => "application/wasm",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".ogg" => "audio/ogg",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        _ => "application/octet-stream",
    };
}
