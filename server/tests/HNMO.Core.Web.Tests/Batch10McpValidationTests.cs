// <copyright file="Batch10McpValidationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Reflection;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Web.AdminPanel.Mcp;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

/// <summary>Tests MCP boundary input validation and structured error mapping across all tool classes.</summary>
[TestFixture]
internal sealed class Batch10McpValidationTests
{
    /// <summary>Verifies all 11 MCP tool classes expose 70 tools and validation failures return structured errors without stack traces.</summary>
    [Test]
    public void AllElevenClassesAndSeventyToolsArePresent()
    {
        var toolTypes = typeof(AdminMcpExtensions).Assembly.GetTypes()
            .Where(t => t.IsClass && t.IsPublic && t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .ToList();
        Assert.That(toolTypes, Has.Count.EqualTo(11));

        var count = toolTypes.Sum(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Count(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null));
        Assert.That(count, Is.EqualTo(70));
    }

    /// <summary>AdminToolExecution maps JsonException, FormatException, OverflowException, and ArgumentException to validation without leaking stack traces.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminToolExecutionMapsInputAndUnexpectedExceptionsSafelyAsync()
    {
        AssertValidation(await AdminToolExecution.RunAsync<object>(() => throw new JsonException("bad json"), NullLogger.Instance).ConfigureAwait(false));
        AssertValidation(await AdminToolExecution.RunAsync<object>(() => throw new FormatException("bad guid"), NullLogger.Instance).ConfigureAwait(false));
        AssertValidation(await AdminToolExecution.RunAsync<object>(() => throw new OverflowException("too big"), NullLogger.Instance).ConfigureAwait(false));
        AssertValidation(await AdminToolExecution.RunAsync<object>(() => throw new ArgumentException("bad arg"), NullLogger.Instance).ConfigureAwait(false));

        var unexpected = await AdminToolExecution.RunAsync<object>(() => throw new InvalidOperationException("secret-stack-token"), NullLogger.Instance).ConfigureAwait(false);
        Assert.That(unexpected.IsError, Is.True);
        Assert.That(unexpected.Meta?["hnmo/errorKind"]?.ToString(), Is.EqualTo("internal"));
        var text = ((TextContentBlock)unexpected.Content[0]).Text;
        Assert.That(text, Does.Not.Contain("secret-stack-token"));
        Assert.That(text, Does.Not.Contain("InvalidOperationException"));
    }

    /// <summary>Invalid IDs, empty GUIDs, negative/out-of-range numbers, undefined enums, and oversized inputs fail cleanly with validation errorKind.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ToolClassesRejectInvalidInputsBeforeTouchingOperationsAsync()
    {
        var readTools = new AdminReadTools(null!, null!, null!, null!, null!, null!, NullLogger<AdminReadTools>.Instance);
        AssertValidation(await readTools.AccountsSearchAsync(offset: -1).ConfigureAwait(false));
        AssertValidation(await readTools.AccountsSearchAsync(limit: 101).ConfigureAwait(false));
        AssertValidation(await readTools.AccountsGetAsync("   ").ConfigureAwait(false));
        AssertValidation(await readTools.ConfigGetAsync("ItemDefinition", Guid.Empty).ConfigureAwait(false));
        AssertValidation(await readTools.ConfigSearchAsync(new string('a', AdminToolValidation.MaxIdentifierLength + 1)).ConfigureAwait(false));
        AssertValidation(await readTools.MinigamesLeaderboardAsync(days: 0).ConfigureAwait(false));
        AssertValidation(await readTools.PlayersListAsync(serverId: -1).ConfigureAwait(false));

        var writeTools = new AdminWriteTools(null!, null!, null!, null!, null!, null!, NullLogger<AdminWriteTools>.Instance);
        AssertValidation(await writeTools.AccountsCreateAsync("", "pw").ConfigureAwait(false));
        AssertValidation(await writeTools.AccountsSetStateAsync("alice", (AccountState)999).ConfigureAwait(false));
        AssertValidation(await writeTools.CashShopGrantAsync("alice", (CashShopCoinType)999, 10).ConfigureAwait(false));
        AssertValidation(await writeTools.CashShopGrantAsync("alice", CashShopCoinType.WCoinC, 0).ConfigureAwait(false));
        AssertValidation(await writeTools.ServerStartAsync(-1).ConfigureAwait(false));
        AssertValidation(await writeTools.CastleSiegeSetTaxesAsync(-1, 0, 0).ConfigureAwait(false));
        AssertValidation(await writeTools.CastleSiegeRemoveRegistrationAsync(0, Guid.Empty, "reason").ConfigureAwait(false));
        AssertValidation(await writeTools.AccountsDeleteRetentionAsync(-5).ConfigureAwait(false));
        AssertValidation(await writeTools.PlayersBanAsync("hero", "  ").ConfigureAwait(false));

        var opReadTools = new AdminOperationReadTools(null!, null!, null!, null!, NullLogger<AdminOperationReadTools>.Instance);
        AssertValidation(await opReadTools.CashShopGetBalanceAsync(" ").ConfigureAwait(false));
        AssertValidation(await opReadTools.LogsSearchAsync(limit: 0).ConfigureAwait(false));

        var auditTools = new AuditWriteTools(null!, NullLogger<AuditWriteTools>.Instance);
        AssertValidation(await auditTools.AuditRevertAsync(Guid.Empty).ConfigureAwait(false));

        var cfgReadTools = new ConfigurationReadTools(null!, null!, null!, NullLogger<ConfigurationReadTools>.Instance);
        AssertValidation(await cfgReadTools.ContentListAsync(" ").ConfigureAwait(false));
        AssertValidation(await cfgReadTools.SpawnsListAsync(0, offset: -1).ConfigureAwait(false));
        AssertValidation(await cfgReadTools.DropsExplainAsync(1, 0, limit: 200).ConfigureAwait(false));

        var cfgWriteTools = new ConfigurationWriteTools(null!, null!, null!, null!, null!, NullLogger<ConfigurationWriteTools>.Instance);
        AssertValidation(await cfgWriteTools.RatesSetAsync(-1f, 1f).ConfigureAwait(false));
        AssertValidation(await cfgWriteTools.RatesSetAsync(float.NaN, 1f).ConfigureAwait(false));
        AssertValidation(await cfgWriteTools.ContentSetActiveAsync(activateIds: [Guid.Empty]).ConfigureAwait(false));
        AssertValidation(await cfgWriteTools.ContentSetActiveAsync(deactivateIds: Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()).ToList()).ConfigureAwait(false));
        AssertValidation(await cfgWriteTools.DropsUpdateAsync(Guid.NewGuid(), 1.5).ConfigureAwait(false));
        AssertValidation(await cfgWriteTools.DropsUpdateAsync(Guid.NewGuid(), double.NaN).ConfigureAwait(false));
        AssertValidation(await cfgWriteTools.SpawnsUpdateAsync(Guid.Empty, "{}").ConfigureAwait(false));
        AssertValidation(await cfgWriteTools.SpawnsUpdateAsync(Guid.NewGuid(), new string('x', AdminToolValidation.MaxJsonLength + 1)).ConfigureAwait(false));
        AssertValidation(await cfgWriteTools.CharactersAddItemAsync("hero", 0, -1).ConfigureAwait(false));
        AssertValidation(await cfgWriteTools.PluginsSetActiveAsync(Guid.Empty, true).ConfigureAwait(false));

        var liveReadTools = new LiveGameReadTools(null!, NullLogger<LiveGameReadTools>.Instance);
        AssertValidation(await liveReadTools.PlayersGetAsync(string.Empty).ConfigureAwait(false));

        var liveWriteTools = new LiveGameWriteTools(null!, NullLogger<LiveGameWriteTools>.Instance);
        AssertValidation(await liveWriteTools.PlayersTeleportAsync("", 0, 10, 10).ConfigureAwait(false));
        AssertValidation(await liveWriteTools.PlayersSetLevelAsync("hero", 0).ConfigureAwait(false));
        AssertValidation(await liveWriteTools.EventsStartAsync(-1, "BloodCastle").ConfigureAwait(false));
        AssertValidation(await liveWriteTools.PlayersGiveItemAsync("hero", null!).ConfigureAwait(false));

        var pluginReadTools = new PluginOperationReadTools(null!, NullLogger<PluginOperationReadTools>.Instance);
        AssertValidation(await pluginReadTools.PluginOperationsReadAsync(" ").ConfigureAwait(false));
        AssertValidation(await pluginReadTools.PluginOperationsReadAsync("op", new string('x', AdminToolValidation.MaxJsonLength + 1)).ConfigureAwait(false));

        var pluginWriteTools = new PluginOperationWriteTools(null!, NullLogger<PluginOperationWriteTools>.Instance);
        AssertValidation(await pluginWriteTools.PluginOperationsExecuteAsync(" ").ConfigureAwait(false));
    }

    private static void AssertValidation(CallToolResult result)
    {
        Assert.That(result.IsError, Is.True);
        Assert.That(result.Meta?["hnmo/errorKind"]?.ToString(), Is.EqualTo("validation"));
    }
}
