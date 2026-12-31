// <copyright file="EmptySchemaRecoveryEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Linq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Observed row counts used to decide if an unseeded schema can safely resume initial seeding.</summary>
public sealed record EmptySchemaRowCounts(
    int AccountCount,
    int CharacterCount,
    int GameConfigurationCount,
    int GameClientDefinitionCount,
    int ConfigurationUpdateStateCount);

/// <summary>Result of evaluating whether an interrupted first-start schema can safely auto-recover.</summary>
public sealed record EmptySchemaRecoveryDecision(
    bool ShouldResumeInitialSeeding,
    bool IsPopulatedDatabase,
    bool IsPartialSeededConfigOnly,
    string ReasonEn,
    string ReasonVi);

/// <summary>
/// Safe Empty-Schema Auto-Recovery evaluator:
/// allows resuming initial data seeding ONLY when zero accounts, characters, client definitions,
/// and update state rows exist — never wiping or reseeding a populated database.
/// </summary>
public static class EmptySchemaRecoveryEvaluator
{
    /// <summary>Evaluates row counts fail-closed.</summary>
    /// <param name="counts">Observed row counts.</param>
    /// <returns>Deterministic <see cref="EmptySchemaRecoveryDecision"/>.</returns>
    public static EmptySchemaRecoveryDecision Evaluate(EmptySchemaRowCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);

        if (counts.AccountCount < 0 ||
            counts.CharacterCount < 0 ||
            counts.GameConfigurationCount < 0 ||
            counts.GameClientDefinitionCount < 0 ||
            counts.ConfigurationUpdateStateCount < 0)
        {
            return new EmptySchemaRecoveryDecision(
                ShouldResumeInitialSeeding: false,
                IsPopulatedDatabase: true,
                IsPartialSeededConfigOnly: false,
                ReasonEn: "Negative row counts refused (fail-closed; no database wipe).",
                ReasonVi: "Từ chối số lượng bản ghi âm (an toàn fail-closed; không xóa dữ liệu).");
        }

        if (counts.AccountCount > 0 ||
            counts.CharacterCount > 0 ||
            counts.GameClientDefinitionCount > 0 ||
            counts.ConfigurationUpdateStateCount > 0)
        {
            return new EmptySchemaRecoveryDecision(
                ShouldResumeInitialSeeding: false,
                IsPopulatedDatabase: true,
                IsPartialSeededConfigOnly: false,
                ReasonEn: "Database already contains player or configuration data; auto-recovery refused to preserve existing data.",
                ReasonVi: "Cơ sở dữ liệu đã có tài khoản, nhân vật hoặc cấu hình; không tự động khởi tạo lại để bảo vệ dữ liệu.");
        }

        bool partialConfigOnly = counts.GameConfigurationCount > 0;
        return new EmptySchemaRecoveryDecision(
            ShouldResumeInitialSeeding: true,
            IsPopulatedDatabase: false,
            IsPartialSeededConfigOnly: partialConfigOnly,
            ReasonEn: partialConfigOnly
                ? "Partial first-start GameConfiguration detected with 0 accounts/characters/client definitions; safe to resume initial seeding."
                : "Empty unseeded schema detected (0 accounts/characters/configuration); safe to resume initial seeding.",
            ReasonVi: partialConfigOnly
                ? "Phát hiện cấu hình khởi tạo dở dang với 0 tài khoản/nhân vật/client; an toàn để tiếp tục khởi tạo dữ liệu ban đầu."
                : "Phát hiện schema trống chưa nạp dữ liệu (0 tài khoản/nhân vật/cấu hình); an toàn để tiếp tục nạp dữ liệu ban đầu.");
    }

    /// <summary>Probes an <see cref="IContext"/> for empty-schema recovery eligibility.</summary>
    /// <param name="context">Persistence context.</param>
    /// <returns>Deterministic <see cref="EmptySchemaRecoveryDecision"/>.</returns>
    public static async ValueTask<EmptySchemaRecoveryDecision> ProbeAsync(IContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            // These two small tables answer it for every host whose first start ended. Players are not read then:
            // GetAsync loads each account with all its characters and items, which takes long and fails when two storages
            // hold the same kind of item.
            var clientDefs = (await context.GetAsync<GameClientDefinition>().ConfigureAwait(false)).Count();
            var updateStates = (await context.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false)).Count();
            if (clientDefs > 0 || updateStates > 0)
            {
                return Evaluate(new EmptySchemaRowCounts(0, 0, 0, clientDefs, updateStates));
            }

            var accounts = (await context.GetAsync<Account>().ConfigureAwait(false)).Count();
            var characters = (await context.GetAsync<Character>().ConfigureAwait(false)).Count();
            var configs = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Count();

            return Evaluate(new EmptySchemaRowCounts(accounts, characters, configs, clientDefs, updateStates));
        }
        catch (Exception ex) when (ex.GetType().Name == "PostgresException" && ex.Message.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
        {
            return new EmptySchemaRecoveryDecision(
                ShouldResumeInitialSeeding: false,
                IsPopulatedDatabase: false,
                IsPartialSeededConfigOnly: false,
                ReasonEn: "Database schema tables do not exist yet; empty-schema auto-recovery skipped.",
                ReasonVi: "Bảng schema cơ sở dữ liệu chưa tồn tại; bỏ qua tự động khôi phục schema trống.");
        }
    }
}
