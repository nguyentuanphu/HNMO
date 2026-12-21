// <copyright file="BridgeRateLimiter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Threading.RateLimiting;
using HNMO.Integrity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;

/// <summary>
/// Shared-NAT-friendly rate limiter configuration for bridge HTTP and WebSocket endpoints (Should-Fix #4).
/// Loopback callers are exempt; relay upgrades and portal auth endpoints allow shared-NAT traffic while keeping
/// tight per-(IP, account) caps against single-account password brute force.
/// Gated by <c>enterprise-security:shield</c> (core body limits, host-token checks, and free player caps remain active).
/// </summary>
internal static class BridgeRateLimiter
{
    public const int PerVisitorLimitPerMinute = 120;
    public const int RelayUpgradeLimitPerMinute = 120;
    public const int WebsiteReadLimitPerMinute = 240;
    public const int AuthSharedNatIpLimitPerMinute = 120;
    public const int AuthPerAccountLimitPerMinute = 12;
    public const int AuthAnonymousIpLimitPerMinute = 60;
    public const int TopUpPendingLimitPerMinute = 12;
    public const int TopUpStatusLimitPerMinute = 24;
    public const int LoopbackLimitPerMinute = 3000;

    private static readonly PartitionedRateLimiter<string> SharedNatAuthIpLimiter =
        PartitionedRateLimiter.Create<string, string>(ipKey =>
            RateLimitPartition.GetTokenBucketLimiter(
                ipKey,
                _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = AuthSharedNatIpLimitPerMinute,
                    TokensPerPeriod = AuthSharedNatIpLimitPerMinute / 6,
                    ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                    AutoReplenishment = true,
                    QueueLimit = 0,
                }));

    public static void Configure(RateLimiterOptions limiter)
        => Configure(limiter, isShieldEnabled: null);

    public static void Configure(RateLimiterOptions limiter, Func<bool>? isShieldEnabled)
    {
        var shieldActive = isShieldEnabled ?? (static () => BridgeRuntimeFeaturePolicy.IsFeatureAllowed("enterprise-security:shield"));
        limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        limiter.AddPolicy("per-visitor", context => PartitionWithShield(context, "per-visitor", PerVisitorLimitPerMinute, shieldActive));
        limiter.AddPolicy("relay-upgrade", context => PartitionWithShield(context, "relay-upgrade", RelayUpgradeLimitPerMinute, shieldActive));
        limiter.AddPolicy("website-read", context => PartitionWithShield(context, "website-read", WebsiteReadLimitPerMinute, shieldActive));
        limiter.AddPolicy("topup-pending", context => PartitionByTokenBucket(context, "topup-pending", TopUpPendingLimitPerMinute));
        limiter.AddPolicy("topup-status", context => PartitionByTokenBucket(context, "topup-status", TopUpStatusLimitPerMinute));
        limiter.AddPolicy("auth-strict", context =>
        {
            if (ExternalVisitorKey(context) is null)
            {
                return LoopbackSafetyPartition("auth-strict");
            }

            return shieldActive()
                ? AuthStrictPartition(context)
                : RateLimitPartition.GetNoLimiter("shield-disabled");
        });
    }

    private static RateLimitPartition<string> PartitionWithShield(
        HttpContext context,
        string policyName,
        int limitPerMinute,
        Func<bool> shieldActive)
    {
        if (ExternalVisitorKey(context) is null)
        {
            return LoopbackSafetyPartition(policyName);
        }

        return shieldActive()
            ? PartitionByTokenBucket(context, policyName, limitPerMinute)
            : RateLimitPartition.GetNoLimiter("shield-disabled");
    }

    private static string? ExternalVisitorKey(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } address && !IPAddress.IsLoopback(address)
            ? address.ToString()
            : null;

    private static RateLimitPartition<string> LoopbackSafetyPartition(string policyName) =>
        RateLimitPartition.GetTokenBucketLimiter(
            $"local:{policyName}",
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = LoopbackLimitPerMinute,
                TokensPerPeriod = Math.Max(1, LoopbackLimitPerMinute / 6),
                ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                AutoReplenishment = true,
                QueueLimit = 0,
            });

    private static RateLimitPartition<string> PartitionByTokenBucket(HttpContext context, string policyName, int limitPerMinute)
    {
        if (ExternalVisitorKey(context) is not { } visitorKey)
        {
            return LoopbackSafetyPartition(policyName);
        }

        return RateLimitPartition.GetTokenBucketLimiter(
            visitorKey,
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = limitPerMinute,
                TokensPerPeriod = Math.Max(1, limitPerMinute / 6),
                ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                AutoReplenishment = true,
                QueueLimit = 0,
            });
    }

    private static RateLimitPartition<string> AuthStrictPartition(HttpContext context)
    {
        if (ExternalVisitorKey(context) is not { } ipKey)
        {
            return LoopbackSafetyPartition("auth-strict");
        }

        if (context.Items.TryGetValue(AccountGuessGuard.RateLimitLoginNameKey, out var rawLogin)
            && rawLogin is string login
            && !string.IsNullOrWhiteSpace(login))
        {
            return RateLimitPartition.Get(
                $"{ipKey}\n{login}",
                _ => new ChainedAccountAndIpLimiter(
                    ipKey,
                    new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
                    {
                        TokenLimit = AuthPerAccountLimitPerMinute,
                        TokensPerPeriod = Math.Max(1, AuthPerAccountLimitPerMinute / 6),
                        ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                        AutoReplenishment = true,
                        QueueLimit = 0,
                    }),
                    SharedNatAuthIpLimiter));
        }

        return RateLimitPartition.GetTokenBucketLimiter(
            $"{ipKey}\n<anon>",
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = AuthAnonymousIpLimitPerMinute,
                TokensPerPeriod = Math.Max(1, AuthAnonymousIpLimitPerMinute / 6),
                ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                AutoReplenishment = true,
                QueueLimit = 0,
            });
    }

    private sealed class ChainedAccountAndIpLimiter(
        string ipKey,
        TokenBucketRateLimiter accountLimiter,
        PartitionedRateLimiter<string> sharedIpLimiter) : RateLimiter
    {
        public override TimeSpan? IdleDuration => accountLimiter.IdleDuration;

        public override RateLimiterStatistics? GetStatistics() => accountLimiter.GetStatistics();

        protected override RateLimitLease AttemptAcquireCore(int permitCount)
        {
            var acctLease = accountLimiter.AttemptAcquire(permitCount);
            if (!acctLease.IsAcquired)
            {
                return acctLease;
            }

            var ipLease = sharedIpLimiter.AttemptAcquire(ipKey, permitCount);
            if (!ipLease.IsAcquired)
            {
                acctLease.Dispose();
                return ipLease;
            }

            return new CombinedLease(acctLease, ipLease);
        }

        protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromCanceled<RateLimitLease>(cancellationToken);
            }

            return ValueTask.FromResult(this.AttemptAcquireCore(permitCount));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                accountLimiter.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class CombinedLease(RateLimitLease first, RateLimitLease second) : RateLimitLease
    {
        public override bool IsAcquired => first.IsAcquired && second.IsAcquired;

        public override IEnumerable<string> MetadataNames => first.MetadataNames.Concat(second.MetadataNames).Distinct();

        public override bool TryGetMetadata(string metadataName, out object? metadata) =>
            first.TryGetMetadata(metadataName, out metadata) || second.TryGetMetadata(metadataName, out metadata);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                second.Dispose();
                first.Dispose();
            }
        }
    }
}
