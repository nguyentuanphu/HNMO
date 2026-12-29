// <copyright file="HnmoBugReportCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.Logging;

/// <summary>Handles bug report commands (F5:54) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoBugReportCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoBugReportCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("33CD0EEA-D442-834B-9D4C-D5FE34D3561B")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoBugReportCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Action code to query recent reports for the player.</summary>
    public const byte ActionList = 0;

    /// <summary>Action code to submit a new bug report.</summary>
    public const byte ActionSubmit = 1;

    private const string UnavailableJson = "{\"enabled\":false,\"ok\":false,\"reports\":[]}";

    /// <inheritdoc />
    public byte Key => 0x54;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 6, 4096, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoBugReportCommandRef)packet.Span;
        var payload = packet.Length >= 7 ? request.Json : string.Empty;
        if (!HnmoF5HandlerGuards.IsSafeText(payload, HnmoF5HandlerGuards.MaxC2JsonLength))
        {
            return;
        }

        if (BugReportsPlugIn.Find(sender.GameContext) is not { } plugIn)
        {
            await sender.InvokeViewPlugInAsync<IHnmoBugReportViewPlugIn>(v => v.ShowBugReportsAsync(UnavailableJson)).ConfigureAwait(false);
            return;
        }

        string responseJson;
        if (request.Action == ActionList)
        {
            responseJson = plugIn.BuildStateJson(sender, true);
        }
        else if (request.Action == ActionSubmit)
        {
            var (kind, summary, detail) = ParsePayload(payload);
            var (ok, error, entry) = plugIn.Submit(sender, kind, summary, detail, sender.GameContext.Clock.UtcNow);
            if (ok && entry is not null)
            {
                sender.Logger.LogInformation("Stored player bug report {ReportId} ({Kind}, {Length} chars).", entry.Id, entry.Kind, detail.Length);
            }

            responseJson = plugIn.BuildStateJson(sender, ok, error, entry?.Id);
        }
        else
        {
            responseJson = plugIn.BuildStateJson(sender, false, "unknown_action");
        }

        await sender.InvokeViewPlugInAsync<IHnmoBugReportViewPlugIn>(v => v.ShowBugReportsAsync(responseJson)).ConfigureAwait(false);
    }

    private static (string Kind, string Summary, string Detail) ParsePayload(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return ("bug", string.Empty, string.Empty);
        }

        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                if (JsonNode.Parse(trimmed) is JsonObject obj)
                {
                    var kind = ReadString(obj, "kind") ?? "bug";
                    var summary = ReadString(obj, "summary") ?? ReadString(obj, "title") ?? string.Empty;
                    var detail = ReadString(obj, "detail") ?? ReadString(obj, "message") ?? ReadString(obj, "description") ?? string.Empty;
                    return (kind, summary, detail);
                }
            }
            catch (JsonException)
            {
                // Fall back to treating raw text as the report body.
            }
        }

        return ("bug", string.Empty, trimmed);
    }

    private static string? ReadString(JsonObject obj, string key)
        => obj.TryGetPropertyValue(key, out var node) && node is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : null;
}
