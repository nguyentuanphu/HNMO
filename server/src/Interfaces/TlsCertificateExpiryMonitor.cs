// <copyright file="TlsCertificateExpiryMonitor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Globalization;

/// <summary>Expiry classification for host TLS/reverse-proxy certificates (<c>HVR-110-CERT-EXPIRY</c>).</summary>
public enum CertificateExpiryState
{
    /// <summary>Certificate has more than 30 days remaining.</summary>
    Valid = 0,

    /// <summary>Certificate expires within 30 days (&gt; 7 days).</summary>
    RenewSoon = 1,

    /// <summary>Certificate expires within 7 days (&gt; 0 days).</summary>
    Critical = 2,

    /// <summary>Certificate has already expired (&lt;= 0 days remaining).</summary>
    Expired = 3,
}

/// <summary>Injectable certificate metadata DTO (zero live network calls).</summary>
public sealed record TlsCertificateDescriptor(
    string SubjectHostname,
    DateTimeOffset NotAfterUtc,
    string? Issuer = null);

/// <summary>Deterministic expiry evaluation result with EN/VI warnings and renewal guidance.</summary>
public sealed record CertificateExpiryEvaluation(
    string SubjectHostname,
    CertificateExpiryState State,
    double DaysRemaining,
    string MessageEn,
    string MessageVi,
    string? GuidanceEn,
    string? GuidanceVi);

/// <summary>
/// Deterministic host TLS &amp; tunnel certificate expiry monitor classifying certificates into
/// <see cref="CertificateExpiryState.Valid"/> (<c>&gt;30d</c>), <see cref="CertificateExpiryState.RenewSoon"/> (<c>&lt;=30d</c>),
/// <see cref="CertificateExpiryState.Critical"/> (<c>&lt;=7d</c>), and <see cref="CertificateExpiryState.Expired"/> (<c>&lt;=0d</c>).
/// </summary>
public static class TlsCertificateExpiryMonitor
{
    /// <summary>Evaluates <paramref name="certificate"/> against <paramref name="nowUtc"/>.</summary>
    public static CertificateExpiryEvaluation Evaluate(
        TlsCertificateDescriptor certificate,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentException.ThrowIfNullOrWhiteSpace(certificate.SubjectHostname);

        var remaining = certificate.NotAfterUtc - nowUtc;
        var days = remaining.TotalDays;
        var host = certificate.SubjectHostname.Trim();

        if (days <= 0.0)
        {
            return new CertificateExpiryEvaluation(
                host,
                CertificateExpiryState.Expired,
                days,
                string.Create(CultureInfo.InvariantCulture, $"TLS certificate for {host} has EXPIRED."),
                string.Create(CultureInfo.InvariantCulture, $"Chứng chỉ TLS cho {host} đã HẾT HẠN."),
                "Renew the HTTPS/reverse-proxy certificate immediately or players will be blocked.",
                "Hãy gia hạn chứng chỉ HTTPS/reverse-proxy ngay lập tức để người chơi không bị chặn.");
        }

        if (days <= 7.0)
        {
            var wholeDays = Math.Max(1, (int)Math.Ceiling(days));
            return new CertificateExpiryEvaluation(
                host,
                CertificateExpiryState.Critical,
                days,
                string.Create(CultureInfo.InvariantCulture, $"TLS certificate for {host} expires in {wholeDays} day(s) (critical)."),
                string.Create(CultureInfo.InvariantCulture, $"Chứng chỉ TLS cho {host} sẽ hết hạn sau {wholeDays} ngày (nguy kịch)."),
                "Trigger certificate renewal now and verify reverse-proxy / tunnel reload.",
                "Hãy gia hạn chứng chỉ ngay và kiểm tra tải lại reverse-proxy / tunnel.");
        }

        if (days <= 30.0)
        {
            var wholeDays = (int)Math.Ceiling(days);
            return new CertificateExpiryEvaluation(
                host,
                CertificateExpiryState.RenewSoon,
                days,
                string.Create(CultureInfo.InvariantCulture, $"TLS certificate for {host} expires in {wholeDays} days (renew soon)."),
                string.Create(CultureInfo.InvariantCulture, $"Chứng chỉ TLS cho {host} sẽ hết hạn sau {wholeDays} ngày (cần gia hạn sớm)."),
                "Schedule certificate renewal before it enters the 7-day critical window.",
                "Lên lịch gia hạn chứng chỉ trước khi vào ngưỡng cảnh báo 7 ngày.");
        }

        return new CertificateExpiryEvaluation(
            host,
            CertificateExpiryState.Valid,
            days,
            string.Create(CultureInfo.InvariantCulture, $"TLS certificate for {host} is valid ({(int)Math.Floor(days)} days remaining)."),
            string.Create(CultureInfo.InvariantCulture, $"Chứng chỉ TLS cho {host} còn hiệu lực ({(int)Math.Floor(days)} ngày)."),
            null,
            null);
    }
}
