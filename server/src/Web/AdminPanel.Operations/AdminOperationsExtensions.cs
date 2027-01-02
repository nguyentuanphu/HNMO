// <copyright file="AdminOperationsExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.ComponentModel;
using System.IO;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Worlds;
using HNMO.Web.AdminPanel.Operations.ItemExchange;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>Registers UI independent admin read operations.</summary>
public static class AdminOperationsExtensions
{
    /// <summary>Adds the read operations to the application.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection for further registration.</returns>
    public static IServiceCollection AddAdminReadOperations(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IServerProvider>(sp => new FallbackServerProvider(sp.GetService<IList<IManageableServer>>()));
        services.TryAddSingleton<AdminChangeConfirmation>();
        services.TryAddSingleton<PanelSaveHistory>();
        services.TryAddSingleton(_ => new SettingsCopyFile());
        services.AddScoped<ConfigurationWriteOperations>();
        services.AddScoped<ShopEditorOperations>();
        services.TryAddSingleton(_ => new ShopPresetUndoFile());
        services.AddScoped<ShopPresetOperations>();
        services.AddScoped<PluginWriteOperations>();
        services.AddScoped<VipAdminOperations>();
        services.AddScoped<ContentActivationOperations>();
        services.AddScoped<ConfigurationTaskOperations>();
        services.AddScoped<CharacterWriteOperations>();
        services.AddScoped<CharacterToolsOperations>();
        services.AddScoped<GmManagerOperations>();
        services.AddScoped<AccountReadOperations>();
        services.AddScoped<ServerReadOperations>();
        services.AddScoped<GuildReadOperations>();
        services.AddScoped<ConfigurationReadOperations>();
        services.AddScoped<PluginReadOperations>();
        services.AddScoped<MiniGameReadOperations>();
        services.AddScoped<ItemExchangeOperations>();
        services.TryAddScoped<IAdminOperationContext, UnconfiguredAdminOperationContext>();
        services.TryAddSingleton<IAdminAuditRepository, UnconfiguredAdminAuditRepository>();
        services.TryAddSingleton<AdminAuditChainMonitor>();
        services.TryAddSingleton<AdminWriteSettings>();
        services.TryAddSingleton<AdminAuditSettings>();
        services.TryAddSingleton<AdminLogAccess>();
        services.TryAddSingleton(new LoggingConfigurationService(Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json")));
        services.AddScoped<AdminOperationExecutor>();
        services.AddScoped<ServerWriteOperations>();
        services.AddScoped<PlayerWriteOperations>();
        services.AddScoped<LiveGameOperations>();
        services.AddScoped<PluginAdminOperations>();
        services.AddScoped<AccountWriteOperations>();
        services.AddScoped<LoginRenameOperations>();
        services.AddScoped<CashShopOperations>();
        services.AddScoped<CastleSiegeOperations>();
        services.AddScoped<LogOperations>();
        services.AddScoped<AuditReadOperations>();
        services.TryAddSingleton(_ => new WorldRegistryService(ResolveWorldsFile(), WorldSeasonExtensions.ParseSeasonKey(HnmoSeasonInstance.Current)));
        services.AddScoped<WorldsOperations>();
        services.AddScoped<CashShopCoinService>();
        services.AddScoped<CashShopCoinDelivery>();
        services.AddScoped<HnmoSkillService>();
        services.AddScoped<BankTopUpService>();
        services.AddScoped<CastleSiegeManagementService>();
        services.AddScoped<MaintenanceToolsOperations>();
        services.AddScoped<JewelBankOperations>();
        services.AddScoped<EconomyDashboardOperations>();
        services.AddScoped<EventRewardsOperations>();
        services.AddScoped<ServerSettingsOperations>();
        services.AddScoped<GiftBoxAdminOperations>();
        services.AddScoped<GremoryCaseAdminOperations>();
        services.AddScoped<BanAdminOperations>();
        services.AddScoped<NewsAdminOperations>();
        services.AddHostedService<GmGiftAuthorityRegistration>();
        services.AddHostedService<GiftCodeClaimAuditRegistration>();
        services.AddHostedService<GiftBoxCollectAuditRegistration>();
        services.AddHostedService<MarketStartupReconciliationService>();
        services.AddHostedService<ClassicOptInMigrationService>();
        return services;
    }

    /// <summary>
    /// The worlds list lives with the other saved state in the package's <c>save</c> folder, not in the program folder,
    /// which a new version of the package replaces. Older copies in the program folder are taken once at start
    /// (<see cref="HnmoSaveFolder.MoveOldStateFiles"/>). Season 9's and the Arena's programs keep their own list (in
    /// <c>save/s9</c> or <c>save/arena</c>), because their server ids start at 0 too. So does Season 6.3 in <c>save/s6</c>
    /// next to a Shared Host, which keeps the list in <c>save</c>: two programs never write one file.
    /// </summary>
    internal static string ResolveWorldsFile() => Path.Combine(
        HnmoSaveFolder.Default.Directory,
        HnmoSeasonInstance.SaveFileFor(HnmoSeasonInstance.Current, HnmoSaveFolder.WorldsFileName, HnmoSeasonInstance.IsSplitSeasonSixEnabled()));

    private sealed class FallbackServerProvider(IList<IManageableServer>? servers) : IServerProvider
    {
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public IList<IManageableServer> Servers { get; } = servers ?? [];
    }
}
