// <copyright file="JewelBankStateWriter.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.JewelBank;

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

/// <summary>
/// Serializes Jewel Bank configuration and account balances into plain-ASCII JSON for packet <c>F5 3B</c> and website APIs.
/// </summary>
public static class JewelBankStateWriter
{
    /// <summary>
    /// The state sent when the Jewel Bank plug-in is turned off, so the window can say so instead of waiting for an answer.
    /// </summary>
    public const string DisabledState = "{\"v\":1,\"enabled\":false,\"jewels\":[],\"pending\":[],\"bagJewels\":[]}";

    /// <summary>Maximum number of newest-first player history entries projected into Jewel Bank state.</summary>
    public const int PlayerHistoryLimit = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Default,
        WriteIndented = false,
    };

    /// <summary>Writes public Jewel Bank configuration/rules (no account balances).</summary>
    /// <param name="engine">Jewel Bank engine.</param>
    /// <returns>Plain-ASCII JSON.</returns>
    public static string WritePublic(JewelBankEngine engine) =>
        WriteAccountState(engine, balances: null, pending: null, masterFree: 0, masterSpent: 0, bagJewels: null);

    /// <summary>Projects bounded newest-first per-account Jewel Bank log entries without exposing other accounts.</summary>
    /// <param name="engine">Jewel Bank engine.</param>
    /// <param name="loginName">Account login name.</param>
    /// <param name="maxEntries">Maximum rows (clamped to <see cref="PlayerHistoryLimit"/>).</param>
    /// <returns>Projected history entries.</returns>
    public static IReadOnlyList<object> ProjectHistory(JewelBankEngine engine, string? loginName, int maxEntries = PlayerHistoryLimit)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return [];
        }

        var limit = Math.Clamp(maxEntries, 1, PlayerHistoryLimit);
        return engine.Store.Read(d => d.Log
            .Where(e => string.Equals(e.LoginName, loginName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.AtUtc)
            .Take(limit)
            .Select(e =>
            {
                var isClearMaster = string.Equals(e.Action, "ClearMaster", StringComparison.OrdinalIgnoreCase);
                var jewel = isClearMaster ? null : engine.FindByKey(e.Detail);
                return (object)new
                {
                    atUtc = DateTime.SpecifyKind(e.AtUtc, DateTimeKind.Utc),
                    timestampUtc = DateTime.SpecifyKind(e.AtUtc, DateTimeKind.Utc),
                    createdAt = DateTime.SpecifyKind(e.AtUtc, DateTimeKind.Utc),
                    action = e.Action,
                    detail = e.Detail,
                    jewelKey = isClearMaster ? null : (jewel?.Key ?? e.Detail),
                    jewelNameEn = jewel?.NameEn,
                    jewelNameVi = jewel?.NameVi,
                    character = isClearMaster ? e.Detail : null,
                    amount = e.Amount,
                    quantity = e.Amount,
                    source = e.Source,
                };
            })
            .ToList());
    }

    /// <summary>Writes full Jewel Bank account state for in-game UI and authenticated website API.</summary>
    /// <param name="engine">Jewel Bank engine.</param>
    /// <param name="balances">The account's balances by jewel key (from the database), or <c>null</c>.</param>
    /// <param name="pending">The website withdrawals waiting for room in a bag, or <c>null</c>.</param>
    /// <param name="masterFree">Free master skill points on current character.</param>
    /// <param name="masterSpent">Spent master skill points on current character.</param>
    /// <param name="bagJewels">Jewel slots currently in the bag (<c>(Slot, Key, NameEn, NameVi, Bound)</c>).</param>
    /// <param name="actionResult">Optional action result code.</param>
    /// <param name="messageEn">Optional English feedback.</param>
    /// <param name="messageVi">Optional Vietnamese feedback.</param>
    /// <param name="loginName">Optional account login name for bounded history projection.</param>
    /// <returns>Plain-ASCII JSON.</returns>
    public static string WriteAccountState(
        JewelBankEngine engine,
        IReadOnlyDictionary<string, int>? balances,
        IReadOnlyList<(string Id, string Key, int Quantity)>? pending,
        int masterFree,
        int masterSpent,
        IReadOnlyList<(byte Slot, string Key, string NameEn, string NameVi, bool Bound)>? bagJewels,
        string? actionResult = null,
        string? messageEn = null,
        string? messageVi = null,
        string? loginName = null)
    {
        var cfg = engine.Configuration;
        balances ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var pendingRows = (pending ?? []).Select(p => new { id = p.Id, key = p.Key, quantity = p.Quantity }).ToList();

        var jewels = cfg.Jewels.Select(j => new
        {
            key = j.Key,
            nameEn = j.NameEn,
            nameVi = j.NameVi,
            group = j.Group,
            number = j.Number,
            enabled = j.Enabled,
            maxCapacity = j.MaxCapacity,
            balance = balances.TryGetValue(j.Key, out var count) ? count : 0,

            // K3: the jewel's bound balance (bound jewels that went in); withdrawn with the key "bound:<key>", they come
            // out bound. It can't pay an escrow or be taken out on the website.
            boundKey = JewelBankEngine.BoundKey(j.Key),
            boundBalance = balances.TryGetValue(JewelBankEngine.BoundKey(j.Key), out var bound) ? bound : 0,
        }).ToList();

        var payload = new
        {
            v = 1,
            enabled = engine.Enabled,
            allowWebsite = cfg.AllowWebsite,
            rules = new
            {
                withdrawZenFee = cfg.WithdrawZenFee,
                depositZenFee = cfg.DepositZenFee,
                safeZoneOnly = cfg.SafeZoneOnly,
                allowClearMasterSkills = cfg.AllowClearMasterSkills,
                clearMasterZen = cfg.ClearMasterZen,
                clearMasterCoins = cfg.ClearMasterCoins,
                clearMasterCoinType = cfg.ClearMasterCoinType.ToString(),
            },
            jewels,
            pending = pendingRows,
            history = ProjectHistory(engine, loginName),
            bagJewels = (bagJewels ?? []).Select(b => new { slot = b.Slot, key = b.Key, nameEn = b.NameEn, nameVi = b.NameVi, bound = b.Bound }).ToList(),
            master = new { freePoints = masterFree, spentPoints = masterSpent },
            @event = actionResult is null ? null : new { result = actionResult, textEn = messageEn, textVi = messageVi },
        };

        return EscapeNonAscii(JsonSerializer.Serialize(payload, JsonOptions));
    }

    private static string EscapeNonAscii(string json)
    {
        var sb = new StringBuilder(json.Length);
        foreach (var c in json)
        {
            if (c <= 0x7F)
            {
                sb.Append(c);
            }
            else
            {
                sb.Append("\\u");
                sb.Append(((int)c).ToString("x4"));
            }
        }

        return sb.ToString();
    }
}
