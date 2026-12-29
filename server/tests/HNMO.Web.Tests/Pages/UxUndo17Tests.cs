// <copyright file="UxUndo17Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// UX-UNDO-17: Unit tests for <see cref="UndoDependencyWarningEvaluator"/> covering independent rollbacks,
/// coupled-setting warnings (Seasons/Ports/PG16 Pool, Rates/ActiveEvents, SharedHost), and EN/VI parity.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class UxUndo17Tests
{
    /// <summary>
    /// Independent setting changes emit zero dependency warnings.
    /// </summary>
    [Test]
    public void IndependentRollbackEmitsNoWarnings()
    {
        var diff = PanelSaveDiffFormatter.FormatJson("{\"MiningCooldownSeconds\":20}", "{\"MiningCooldownSeconds\":45}");
        var warnings = UndoDependencyWarningEvaluator.Evaluate(
            "qol-settings",
            diff,
            new UndoDependencyWarningEvaluator.DependencyContext(HasActiveEvents: true, PgPoolBudgetTight: true, PortsAllocatedCount: 4));

        Assert.That(warnings, Is.Empty);
    }

    /// <summary>
    /// Reverting Seasons flags when ports are allocated or PG16 pool is tight emits SEASONS_PORTS_POOL in EN and VI.
    /// </summary>
    [Test]
    public void SeasonsRollbackWithPortsAndPoolBudgetEmitsCoupledWarningInEnAndVi()
    {
        var diff = PanelSaveDiffFormatter.FormatJson("{\"SeasonNineEnabled\":true}", "{\"SeasonNineEnabled\":false}");
        var warnings = UndoDependencyWarningEvaluator.Evaluate(
            "seasons",
            diff,
            new UndoDependencyWarningEvaluator.DependencyContext(PgPoolBudgetTight: true, PortsAllocatedCount: 3));

        Assert.That(warnings.Select(w => w.RuleId), Does.Contain("SEASONS_PORTS_POOL"));
        var warning = warnings.Single(w => w.RuleId == "SEASONS_PORTS_POOL");
        Assert.That(warning.MessageEn, Does.Contain("PostgreSQL 16"));
        Assert.That(warning.MessageVi, Does.Contain("PostgreSQL 16"));
    }

    /// <summary>
    /// Reverting Rates while an event is active emits RATES_ACTIVE_EVENT and honors current UI culture.
    /// </summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="expectedFragment">Expected localized substring.</param>
    [TestCase("en", "in-game event is currently active")]
    [TestCase("vi", "Đang có sự kiện hoạt động")]
    public void RatesRollbackDuringActiveEventEmitsLocalizedWarning(string language, string expectedFragment)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        try
        {
            var diff = PanelSaveDiffFormatter.FormatJson("{\"ExpMultiplier\":5.0}", "{\"ExpMultiplier\":2.0}");
            var warnings = UndoDependencyWarningEvaluator.Evaluate(
                "rate-tuning",
                diff,
                new UndoDependencyWarningEvaluator.DependencyContext(HasActiveEvents: true));

            Assert.That(warnings, Has.Count.EqualTo(1));
            Assert.That(warnings[0].RuleId, Is.EqualTo("RATES_ACTIVE_EVENT"));
            Assert.That(warnings[0].LocalizedMessage, Does.Contain(expectedFragment));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
