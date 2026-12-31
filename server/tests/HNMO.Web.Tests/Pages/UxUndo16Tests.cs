// <copyright file="UxUndo16Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// UX-UNDO-16: Unit tests for <see cref="ConfigPresetTransferHelper"/> covering secret/IP stripping,
/// deterministic round-trip export/import, and fail-closed schema/bounds validation.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class UxUndo16Tests
{
    /// <summary>
    /// Verifies export strips DB passwords, OAuth/Stripe keys, host tokens, and IPs,
    /// and round-trip import succeeds cleanly.
    /// </summary>
    [Test]
    public void ExportStripsSecretsAndIpsAndRoundTripImportSucceeds()
    {
        var rawConfig = """
            {
              "ExpMultiplier": 5.5,
              "DropRatePercent": 45,
              "DbPassword": "raw-db-password",
              "StripeSecretKey": "sk_live_secret",
              "GoogleOAuthClientSecret": "oauth-secret",
              "HostToken": "host-tok-123",
              "BindIp": "192.168.1.50",
              "ServerIp": "10.0.0.5",
              "$type": "Evil.Type, Assembly"
            }
            """;

        var exportedJson = ConfigPresetTransferHelper.ExportPresetJson(
            "rates",
            "Season 6 5x Weekend",
            rawConfig,
            new DateTime(2026, 12, 29, 16, 40, 0, DateTimeKind.Utc));

        Assert.That(exportedJson, Does.Not.Contain("raw-db-password"));
        Assert.That(exportedJson, Does.Not.Contain("sk_live_secret"));
        Assert.That(exportedJson, Does.Not.Contain("oauth-secret"));
        Assert.That(exportedJson, Does.Not.Contain("host-tok-123"));
        Assert.That(exportedJson, Does.Not.Contain("192.168.1.50"));
        Assert.That(exportedJson, Does.Not.Contain("10.0.0.5"));
        Assert.That(exportedJson, Does.Not.Contain("$type"));
        Assert.That(exportedJson, Does.Contain("ExpMultiplier"));
        Assert.That(exportedJson, Does.Contain("DropRatePercent"));

        var imported = ConfigPresetTransferHelper.TryImportPreset(exportedJson);
        Assert.That(imported.IsValid, Is.True);
        Assert.That(imported.Preset, Is.Not.Null);
        Assert.That(imported.Preset!.Category, Is.EqualTo("rates"));
        Assert.That(imported.Preset.Settings["ExpMultiplier"].GetDouble(), Is.EqualTo(5.5));
        Assert.That(imported.Preset.Settings["DropRatePercent"].GetDouble(), Is.EqualTo(45.0));
    }

    /// <summary>
    /// Verifies out-of-range numeric values are rejected fail-closed with EN/VI errors.
    /// </summary>
    [Test]
    public void ImportRejectsOutOfRangeNumericValuesFailClosed()
    {
        var json = ConfigPresetTransferHelper.ExportPresetJson(
            "rates",
            "Broken Rates",
            "{\"ExpMultiplier\": 99999, \"DropRatePercent\": 150}");

        var result = ConfigPresetTransferHelper.TryImportPreset(json);
        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Preset, Is.Null);
        Assert.That(result.ErrorsEn, Has.Count.EqualTo(2));
        Assert.That(result.ErrorsVi, Has.Count.EqualTo(2));
        Assert.That(result.ErrorsEn[0], Does.Contain("outside allowed range"));
        Assert.That(result.ErrorsVi[0], Does.Contain("ngoài khoảng cho phép"));
    }

    /// <summary>
    /// Verifies malformed JSON, unsupported schema version, untrusted categories, and injected secret keys fail closed.
    /// </summary>
    /// <param name="payload">The untrusted or malformed payload.</param>
    [TestCase("")]
    [TestCase("{broken-json")]
    [TestCase("{\"SchemaVersion\":99,\"Category\":\"rates\",\"PresetName\":\"X\",\"ExportedAtUtc\":\"2026-12-29T00:00:00Z\",\"Settings\":{}}")]
    [TestCase("{\"SchemaVersion\":1,\"Category\":\"system\",\"PresetName\":\"X\",\"ExportedAtUtc\":\"2026-12-29T00:00:00Z\",\"Settings\":{}}")]
    [TestCase("{\"SchemaVersion\":1,\"Category\":\"gameplay\",\"PresetName\":\"X\",\"ExportedAtUtc\":\"2026-12-29T00:00:00Z\",\"Settings\":{\"DbPassword\":\"hack\"}}")]
    public void ImportRejectsMalformedUnsupportedAndUntrustedPayloads(string payload)
    {
        var result = ConfigPresetTransferHelper.TryImportPreset(payload);
        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Preset, Is.Null);
        Assert.That(result.ErrorsEn, Is.Not.Empty);
        Assert.That(result.ErrorsVi, Is.Not.Empty);
    }
}
