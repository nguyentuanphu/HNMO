// <copyright file="Batch64EscrowCreationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Security.Claims;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Tests for Batch #64 Point 2: Escrow creation validation, fee math, compliance gates, offline cancel, public browse, and account view.</summary>
[TestFixture]
internal sealed class Batch64EscrowCreationTests
{
    private static readonly DateTime NowUtc = new(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Feature is OFF by default and compliance-gated real-money/credit modes require explicit acknowledgement.</summary>
    [Test]
    public void DefaultsAreOffAndComplianceGatesRequireExplicitAcknowledgement()
    {
        var cfg = new EscrowConfiguration();
        Assert.Multiple(() =>
        {
            Assert.That(cfg.Enabled, Is.False);
            Assert.That(cfg.FeePercent, Is.EqualTo(2.5));
            Assert.That(cfg.MinFee, Is.EqualTo(1));
            Assert.That(cfg.MaxFee, Is.Zero);
            Assert.That(cfg.MaxOpenContractsPerAccount, Is.EqualTo(10));
            Assert.That(cfg.DefaultDeadlineHours, Is.EqualTo(24));
            Assert.That(cfg.MaxDeadlineHours, Is.EqualTo(168));
            Assert.That(cfg.MinAccountAgeDays, Is.EqualTo(3));
            Assert.That(cfg.PostEscrowTradeCooldownHours, Is.EqualTo(24));
            Assert.That(cfg.HighValueThresholdCoins, Is.EqualTo(1_000));
            Assert.That(cfg.HighValueThresholdZen, Is.EqualTo(100_000_000));
            Assert.That(cfg.HighValueThresholdJewels, Is.EqualTo(50));
            Assert.That(cfg.DirectVndEnabled, Is.False);
            Assert.That(cfg.HostVndEnabled, Is.False);
            Assert.That(cfg.TradeCreditEnabled, Is.False);
            Assert.That(cfg.IsDirectVndActive, Is.False);
            Assert.That(cfg.IsHostVndActive, Is.False);
            Assert.That(cfg.IsTradeCreditActive, Is.False);
        });

        // Turning flags on without compliance acknowledgement keeps them inactive.
        cfg.DirectVndEnabled = true;
        cfg.HostVndEnabled = true;
        cfg.TradeCreditEnabled = true;
        Assert.Multiple(() =>
        {
            Assert.That(cfg.IsDirectVndActive, Is.False);
            Assert.That(cfg.IsHostVndActive, Is.False);
            Assert.That(cfg.IsTradeCreditActive, Is.False);
        });

        cfg.DirectVndComplianceAcknowledged = true;
        cfg.HostVndComplianceAcknowledged = true;
        cfg.TradeCreditComplianceAcknowledged = true;
        Assert.Multiple(() =>
        {
            Assert.That(cfg.IsDirectVndActive, Is.True);
            Assert.That(cfg.IsHostVndActive, Is.True);
            Assert.That(cfg.IsTradeCreditActive, Is.True);
        });

        var plugin = CreatePlugIn(cfg);
        var disabled = plugin.CreateContractValidated(ValidRequest(), NowUtc);
        Assert.That(disabled.Error, Is.EqualTo(EscrowCreateError.FeatureDisabled));
    }

    /// <summary>Validates every creation refusal error without persisting anything.</summary>
    [Test]
    public void ValidationErrorsRejectAndPersistNothing()
    {
        var store = new InMemoryStateStore();
        var cfg = new EscrowConfiguration { Enabled = true, RequireSecondPassword = true, MinAccountAgeDays = 3, MaxOpenContractsPerAccount = 10 };
        var plugin = new EscrowContractsPlugIn { Configuration = cfg, StateStore = store };

        Assert.Multiple(() =>
        {
            Assert.That(plugin.CreateContractValidated(null, NowUtc).Error, Is.EqualTo(EscrowCreateError.InvalidRequest));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { IsAuthenticated = false }, NowUtc).Error, Is.EqualTo(EscrowCreateError.NotSignedIn));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { SellerLogin = " " }, NowUtc).Error, Is.EqualTo(EscrowCreateError.NotSignedIn));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { ProvidedSecondPassword = "wrong" }, NowUtc).Error, Is.EqualTo(EscrowCreateError.SecondPasswordInvalid));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { AccountRegisteredUtc = NowUtc.AddDays(-2) }, NowUtc).Error, Is.EqualTo(EscrowCreateError.AccountTooNew));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { OfferedItems = [], OfferedZen = 0, OfferedJewels = new Dictionary<string, long>() }, NowUtc).Error, Is.EqualTo(EscrowCreateError.EmptyGoods));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { OfferedZen = -1 }, NowUtc).Error, Is.EqualTo(EscrowCreateError.InvalidRequest));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { OfferedItems = [new EscrowOfferedItem { Group = 13, Number = 20, Name = "Banned Ring" }] }, NowUtc).Error, Is.EqualTo(EscrowCreateError.BannedItem));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { PriceAmount = 0 }, NowUtc).Error, Is.EqualTo(EscrowCreateError.InvalidPrice));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { PriceCurrency = "FakeCoin" }, NowUtc).Error, Is.EqualTo(EscrowCreateError.InvalidPrice));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { TargetBuyer = "seller1" }, NowUtc).Error, Is.EqualTo(EscrowCreateError.SelfTargetBuyer));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { TargetBuyer = "SellerHero" }, NowUtc).Error, Is.EqualTo(EscrowCreateError.SelfTargetBuyer));

            // High-value confirmation checks across coins, zen, and jewels.
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { PriceCurrency = "WCoinC", PriceAmount = 1_000, ConfirmHighValue = false }, NowUtc).Error, Is.EqualTo(EscrowCreateError.HighValueConfirmationRequired));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { PriceCurrency = "Zen", PriceAmount = 100_000_000, ConfirmHighValue = false }, NowUtc).Error, Is.EqualTo(EscrowCreateError.HighValueConfirmationRequired));
            Assert.That(plugin.CreateContractValidated(ValidRequest() with { OfferedJewels = new Dictionary<string, long> { ["JewelBless"] = 50 }, ConfirmHighValue = false }, NowUtc).Error, Is.EqualTo(EscrowCreateError.HighValueConfirmationRequired));
        });

        Assert.That(store.Read<EscrowContractsPlugIn.EscrowState>(cfg.FileName, EscrowContractsPlugIn.SectionKey), Is.Null);

        // With ConfirmHighValue = true, high-value contract succeeds.
        var confirmed = plugin.CreateContractValidated(
            ValidRequest() with { PriceCurrency = "WCoinC", PriceAmount = 1_000, ConfirmHighValue = true },
            NowUtc);
        Assert.That(confirmed.Success, Is.True);

        // Fill remaining 9 slots to hit default cap of 10; 11th must fail.
        for (var i = 0; i < 9; i++)
        {
            Assert.That(plugin.CreateContractValidated(ValidRequest(), NowUtc).Success, Is.True);
        }

        Assert.That(plugin.CreateContractValidated(ValidRequest(), NowUtc).Error, Is.EqualTo(EscrowCreateError.TooManyOpenContracts));
    }

    /// <summary>Verifies fee math (0%, 2.5%, min 1 when &gt; 0%, max cap 0 = uncapped, clamped at 25%, seller/buyer/split payer), deadline clamping, and host time zone formatting.</summary>
    [Test]
    public void FeeMathDeadlineClampAndHostTimeZoneFormattingWork()
    {
        var plugin = CreatePlugIn(new EscrowConfiguration
        {
            Enabled = true,
            RequireSecondPassword = false,
            FeePercent = 0,
            MinFee = 5,
            MaxFee = 0,
            FeePayer = EscrowFeePayer.Seller,
        });
        Assert.That(plugin.ComputeFee(10_000), Is.Zero); // Min fee does NOT apply when percent == 0.

        plugin.Configuration!.FeePercent = 2.5;
        plugin.Configuration.MinFee = 1;
        plugin.Configuration.MaxFee = 0;
        var sellerBreakdown = plugin.ComputeFeeBreakdown(1_000);
        Assert.Multiple(() =>
        {
            Assert.That(sellerBreakdown.Fee, Is.EqualTo(25));
            Assert.That(sellerBreakdown.TotalBuyerDebit, Is.EqualTo(1_000));
            Assert.That(sellerBreakdown.NetSellerProceeds, Is.EqualTo(975));
            Assert.That(plugin.ComputeFee(1), Is.EqualTo(1)); // Min fee applies when percent > 0.
        });

        plugin.Configuration.FeePayer = EscrowFeePayer.Buyer;
        plugin.Configuration.MaxFee = 100;
        var buyerBreakdown = plugin.ComputeFeeBreakdown(10_000);
        Assert.Multiple(() =>
        {
            Assert.That(buyerBreakdown.Fee, Is.EqualTo(100)); // Capped at MaxFee.
            Assert.That(buyerBreakdown.TotalBuyerDebit, Is.EqualTo(10_100));
            Assert.That(buyerBreakdown.NetSellerProceeds, Is.EqualTo(10_000));
        });

        plugin.Configuration.FeePercent = 99; // Clamped to 25%.
        plugin.Configuration.MaxFee = 0;
        plugin.Configuration.FeePayer = EscrowFeePayer.Split;
        var splitBreakdown = plugin.ComputeFeeBreakdown(100);
        Assert.Multiple(() =>
        {
            Assert.That(splitBreakdown.Fee, Is.EqualTo(25));
            Assert.That(splitBreakdown.TotalBuyerDebit - splitBreakdown.NetSellerProceeds, Is.EqualTo(25));
        });

        // Deadline clamping: default 24h, min 1h, max 168h.
        var defaultRes = plugin.CreateContractValidated(ValidRequest() with { DeadlineHours = null }, NowUtc);
        var minRes = plugin.CreateContractValidated(ValidRequest() with { DeadlineHours = -5 }, NowUtc);
        var maxRes = plugin.CreateContractValidated(ValidRequest() with { DeadlineHours = 999 }, NowUtc);
        Assert.Multiple(() =>
        {
            Assert.That(defaultRes.Contract!.DeadlineUtc, Is.EqualTo(NowUtc.AddHours(24)));
            Assert.That(minRes.Contract!.DeadlineUtc, Is.EqualTo(NowUtc.AddHours(1)));
            Assert.That(maxRes.Contract!.DeadlineUtc, Is.EqualTo(NowUtc.AddHours(168)));
            Assert.That(defaultRes.Contract.CreatedDisplay, Does.Contain("UTC"));
            Assert.That(defaultRes.Contract.DeadlineDisplay, Does.Contain("UTC"));
        });
    }

    /// <summary>Verifies holding cooldown (default 24h) and offline cancellation queueing owed deliveries with EN/VI prompts across all 4 seasons.</summary>
    [Test]
    public void HoldingCooldownOfflineCancelAndAllFourSeasonsWork()
    {
        var store = new InMemoryStateStore();
        var plugin = new EscrowContractsPlugIn
        {
            Configuration = new EscrowConfiguration { Enabled = true, RequireSecondPassword = false, PostEscrowTradeCooldownHours = 24 },
            StateStore = store,
        };

        var serial = Guid.NewGuid();
        foreach (var realm in new[] { "SeasonSix", "SeasonNine", "Arena", "Classic" })
        {
            var res = plugin.CreateContractValidated(
                ValidRequest() with
                {
                    Realm = realm,
                    OfferedItems = [new EscrowOfferedItem { Group = 0, Number = 5, Level = 9, Name = "Blade", Serial = serial }],
                },
                NowUtc);
            Assert.That(res.Success, Is.True, $"Failed for realm {realm}");
        }

        var state = store.Read<EscrowContractsPlugIn.EscrowState>(plugin.Configuration.FileName, EscrowContractsPlugIn.SectionKey)!;
        var targetContract = state.OpenContracts[0];

        // Record completion cooldown (24h).
        var until = plugin.RecordCompletionCooldown(targetContract, NowUtc);
        Assert.Multiple(() =>
        {
            Assert.That(until, Is.EqualTo(NowUtc.AddHours(24)));
            Assert.That(plugin.IsItemOnCooldown(serial, NowUtc.AddHours(23)), Is.True);
            Assert.That(plugin.IsItemOnCooldown(serial, NowUtc.AddHours(24)), Is.False);
            Assert.That(
                plugin.CreateContractValidated(
                    ValidRequest() with { OfferedItems = [new EscrowOfferedItem { Group = 0, Number = 5, Name = "Blade", Serial = serial }] },
                    NowUtc.AddHours(1)).Error,
                Is.EqualTo(EscrowCreateError.ItemOnCooldown));
        });

        // Offline cancel moves contract to history and queues owed delivery with EN/VI prompt.
        var toCancel = state.OpenContracts[1];
        var (wrongSellerOk, wrongErr, _) = plugin.CancelContractOffline(toCancel.Id, "otherUser", NowUtc);
        Assert.Multiple(() =>
        {
            Assert.That(wrongSellerOk, Is.False);
            Assert.That(wrongErr, Is.EqualTo("forbidden"));
        });

        var (ok, err, delivery) = plugin.CancelContractOffline(toCancel.Id, "seller1", NowUtc);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True, err);
            Assert.That(delivery, Is.Not.Null);
            Assert.That(delivery!.AccountLogin, Is.EqualTo("seller1"));
            Assert.That(delivery.PromptEn, Does.Contain("/escrow claim"));
            Assert.That(delivery.PromptVi, Does.Contain("/escrow claim"));
            Assert.That(delivery.Claimed, Is.False);
        });

        // Second cancel attempt fails cleanly.
        Assert.That(plugin.CancelContractOffline(toCancel.Id, "seller1", NowUtc).Success, Is.False);
    }

    /// <summary>Public browse emits Cache-Control: no-store, caps at 100 open non-targeted newest-first contracts, and never leaks logins or serials.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PublicBrowseIsNoStoreMax100NonTargetedAndNeverLeaksLoginsOrSerialsAsync()
    {
        var store = new InMemoryStateStore();
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            RequireSecondPassword = false,
            MaxOpenContractsPerAccount = 200,
            HostVndEnabled = true,
            HostVndComplianceAcknowledged = true,
            BankName = "ExampleBank",
            SellerBondAmount = 500,
        };
        var plugin = new EscrowContractsPlugIn { Configuration = cfg, StateStore = store };

        var secretSerial = Guid.Parse("11111111-2222-3333-4444-555555555555");
        // Add 1 targeted (private) contract — must NOT appear in public browse.
        plugin.CreateContractValidated(
            ValidRequest() with { SellerLogin = "privateSellerLogin", TargetBuyer = "secretBuyerLogin" },
            NowUtc);

        // Add 105 open public contracts.
        for (var i = 0; i < 105; i++)
        {
            plugin.CreateContractValidated(
                ValidRequest() with
                {
                    SellerLogin = $"secretLogin{i}",
                    SellerCharacter = $"Hero{i}",
                    TargetBuyer = null,
                    OfferedItems = [new EscrowOfferedItem { Group = 0, Number = 5, Name = $"Sword{i}", Serial = secretSerial }],
                },
                NowUtc.AddSeconds(i));
        }

        var (status, json, cacheControl) = await InvokePublicBrowseAsync(plugin).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var contracts = doc.RootElement.GetProperty("contracts");
        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(cacheControl, Is.EqualTo("no-store"));
            Assert.That(contracts.GetArrayLength(), Is.EqualTo(EscrowPublicBrowseView.MaxContracts));
            Assert.That(contracts[0].GetProperty("sellerCharacter").GetString(), Is.EqualTo("Hero104")); // Newest first.
            Assert.That(contracts[0].GetProperty("bankName").GetString(), Is.EqualTo("ExampleBank"));
            Assert.That(contracts[0].GetProperty("sellerBondAmount").GetInt64(), Is.EqualTo(500));
            Assert.That(json, Does.Not.Contain("secretLogin"));
            Assert.That(json, Does.Not.Contain("privateSellerLogin"));
            Assert.That(json, Does.Not.Contain("secretBuyerLogin"));
            Assert.That(json, Does.Not.Contain(secretSerial.ToString()));
        });
    }

    /// <summary>Account view requires auth (401), emits no-store, caps at 60 contracts / 100 ledger / 50 payouts, and exposes only the viewer's own login.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountViewRequiresAuthCapsListsAndExposesViewerLoginOnlyAsync()
    {
        var store = new InMemoryStateStore();
        var cfg = new EscrowConfiguration { Enabled = true, RequireSecondPassword = false, MaxOpenContractsPerAccount = 200 };
        var plugin = new EscrowContractsPlugIn { Configuration = cfg, StateStore = store };

        // Anonymous -> 401 with no-store.
        var (anonStatus, _, anonCache) = await InvokeAccountViewAsync(plugin, null).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(anonStatus, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(anonCache, Is.EqualTo("no-store"));
        });

        // Seed 65 contracts where viewer is buyer on counterparty seller's contracts.
        store.Update<EscrowContractsPlugIn.EscrowState>(cfg.FileName, EscrowContractsPlugIn.SectionKey, _ =>
        {
            var s = new EscrowContractsPlugIn.EscrowState();
            for (var i = 0; i < 65; i++)
            {
                s.OpenContracts.Add(new EscrowContractsPlugIn.EscrowContract
                {
                    Id = $"c{i}",
                    SellerLogin = "counterpartySecretLogin",
                    SellerCharacter = "SellerChar",
                    BuyerLogin = "viewerLogin",
                    BuyerCharacter = "ViewerChar",
                    Price = 100,
                    Currency = "Zen",
                    CreatedUtc = NowUtc.AddMinutes(i),
                    DeadlineUtc = NowUtc.AddHours(24),
                });
            }

            for (var i = 0; i < 110; i++)
            {
                s.TradeCreditLedger.Add(new EscrowTradeCreditEntry { Id = $"l{i}", AccountLogin = "viewerLogin", Delta = 1, CreatedUtc = NowUtc.AddMinutes(i) });
            }

            for (var i = 0; i < 60; i++)
            {
                s.PayoutRequests.Add(new EscrowPayoutRequest { Id = $"p{i}", AccountLogin = "viewerLogin", Amount = 10, CreatedUtc = NowUtc.AddMinutes(i) });
            }

            return s;
        });

        var (okStatus, json, okCache) = await InvokeAccountViewAsync(plugin, "viewerLogin").ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var firstContract = root.GetProperty("contracts")[0];
        Assert.Multiple(() =>
        {
            Assert.That(okStatus, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(okCache, Is.EqualTo("no-store"));
            Assert.That(root.GetProperty("contracts").GetArrayLength(), Is.EqualTo(EscrowAccountView.MaxContracts));
            Assert.That(root.GetProperty("tradeCreditLedger").GetArrayLength(), Is.EqualTo(EscrowAccountView.MaxLedgerEntries));
            Assert.That(root.GetProperty("payoutRequests").GetArrayLength(), Is.EqualTo(EscrowAccountView.MaxPayoutRequests));
            Assert.That(firstContract.GetProperty("buyerLogin").GetString(), Is.EqualTo("viewerLogin"));
            Assert.That(firstContract.GetProperty("sellerCharacter").GetString(), Is.EqualTo("SellerChar"));
            Assert.That(json, Does.Not.Contain("counterpartySecretLogin"));
        });
    }

    /// <summary>Provisional escrow route constants are non-empty and distinct.</summary>
    [Test]
    public void RouteConstantsAreDefined()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EscrowEndpoints.PublicBrowseRoute, Is.EqualTo("/api/public/escrow"));
            Assert.That(EscrowEndpoints.AccountViewRoute, Is.EqualTo("/api/escrow/account"));
        });
    }

    private static EscrowContractsPlugIn CreatePlugIn(EscrowConfiguration cfg)
        => new() { Configuration = cfg, StateStore = new InMemoryStateStore() };

    private static EscrowCreateRequest ValidRequest()
        => new()
        {
            IsAuthenticated = true,
            SellerLogin = "seller1",
            SellerCharacter = "SellerHero",
            AccountRegisteredUtc = NowUtc.AddDays(-10),
            AccountSecurityCode = "1234",
            ProvidedSecondPassword = "1234",
            Realm = "s6",
            OfferedItems = [new EscrowOfferedItem { Group = 0, Number = 5, Level = 7, Name = "Blade" }],
            PriceCurrency = "Zen",
            PriceAmount = 500_000,
        };

    private static async Task<(int StatusCode, string Body, string? CacheControl)> InvokePublicBrowseAsync(EscrowContractsPlugIn? plugin)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (plugin is not null)
        {
            services.AddSingleton(plugin);
        }

        await using var provider = services.BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = provider };
        using var stream = new MemoryStream();
        ctx.Response.Body = stream;

        var result = await EscrowEndpoints.HandlePublicBrowseAsync(ctx).ConfigureAwait(false);
        await result.ExecuteAsync(ctx).ConfigureAwait(false);
        stream.Position = 0;
        using var reader = new StreamReader(stream);
        return (ctx.Response.StatusCode, await reader.ReadToEndAsync().ConfigureAwait(false), ctx.Response.Headers.CacheControl.FirstOrDefault());
    }

    private static async Task<(int StatusCode, string Body, string? CacheControl)> InvokeAccountViewAsync(EscrowContractsPlugIn? plugin, string? authenticatedLogin)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (plugin is not null)
        {
            services.AddSingleton(plugin);
        }

        await using var provider = services.BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = provider };
        if (authenticatedLogin is not null)
        {
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, authenticatedLogin)], "Test"));
        }

        using var stream = new MemoryStream();
        ctx.Response.Body = stream;

        var result = await EscrowEndpoints.HandleAccountViewAsync(ctx).ConfigureAwait(false);
        await result.ExecuteAsync(ctx).ConfigureAwait(false);
        stream.Position = 0;
        using var reader = new StreamReader(stream);
        return (ctx.Response.StatusCode, await reader.ReadToEndAsync().ConfigureAwait(false), ctx.Response.Headers.CacheControl.FirstOrDefault());
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}|{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
