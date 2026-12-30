// <copyright file="Pg16PoolTelemetryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Text.Json;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components;
using NUnit.Framework;

/// <summary>
/// Unit and bUnit tests for <see cref="Pg16PoolBudgetTelemetryDto"/> and <see cref="Pg16PoolBudgetBanner"/> (<c>HVR-110-POOL-TELEMETRY</c>).
/// </summary>
[TestFixture]
public sealed class Pg16PoolTelemetryTests
{
    /// <summary>Verifies zero credential leakage and accurate <c>IsOverBudget</c> thresholds across realm counts.</summary>
    [Test]
    public void TelemetryDto_ExposesMetricsWithoutCredentialsAndFlagsOverBudget()
    {
        var ok4 = Pg16PoolBudgetTelemetryDto.Create(configuredRealms: 4, pgMaxConnections: 300);
        Assert.That(ok4.IsOverBudget, Is.False);
        Assert.That(ok4.ReservedHeadroom, Is.EqualTo(DatabaseConnectionLimits.Pg16FixedHeadroom));
        Assert.That(ok4.WarningEn, Is.Null);
        Assert.That(ok4.WarningVi, Is.Null);

        var ok6 = Pg16PoolBudgetTelemetryDto.Create(configuredRealms: 6, pgMaxConnections: 300);
        Assert.That(ok6.IsOverBudget, Is.False);

        var over = Pg16PoolBudgetTelemetryDto.Create(configuredRealms: 8, pgMaxConnections: 100);
        Assert.That(over.IsOverBudget, Is.True);
        Assert.That(over.WarningEn, Is.Not.Null.And.Contains("max_connections"));
        Assert.That(over.WarningVi, Is.Not.Null.And.Contains("max_connections"));

        var json = JsonSerializer.Serialize(over);
        Assert.That(json, Does.Not.Contain("Password"));
        Assert.That(json, Does.Not.Contain("ConnectionString"));
        Assert.That(json, Does.Not.Contain("Host="));
    }

    /// <summary>Verifies EN and VI banner rendering when <c>IsOverBudget</c> is true vs false.</summary>
    [Test]
    public void Pg16PoolBudgetBanner_RendersLocalizedWarningOnlyWhenOverBudget()
    {
        using var ctx = new BunitContext();
        var originalUi = CultureInfo.CurrentUICulture;

        try
        {
            var ok = Pg16PoolBudgetTelemetryDto.Create(configuredRealms: 4, pgMaxConnections: 300);
            var okCut = ctx.Render<Pg16PoolBudgetBanner>(p => p.Add(x => x.TelemetryOverride, ok));
            Assert.That(okCut.Markup.Trim(), Is.Empty);

            var over = Pg16PoolBudgetTelemetryDto.Create(configuredRealms: 8, pgMaxConnections: 100);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var enCut = ctx.Render<Pg16PoolBudgetBanner>(p => p.Add(x => x.TelemetryOverride, over));
            Assert.That(enCut.Markup, Does.Contain("pg16-pool-budget-warning"));
            Assert.That(enCut.Markup, Does.Contain("Raise max_connections"));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            var viCut = ctx.Render<Pg16PoolBudgetBanner>(p => p.Add(x => x.TelemetryOverride, over));
            Assert.That(viCut.Markup, Does.Contain("pg16-pool-budget-warning"));
            Assert.That(viCut.Markup, Does.Contain("Hãy tăng max_connections"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalUi;
        }
    }
}
