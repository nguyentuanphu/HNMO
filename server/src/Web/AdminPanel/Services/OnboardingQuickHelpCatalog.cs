// <copyright file="OnboardingQuickHelpCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.Resources;

/// <summary>
/// Provides strongly-typed access to EN/VI Setup Wizard inline tooltips, Launcher Quick Help,
/// 1-Click Cloudflare Tunnel guide strings, and auto-update notices backed by <c>SetupWizardResources</c>.
/// </summary>
public static class OnboardingQuickHelpCatalog
{
    private static readonly ResourceManager ResourceMgr = new(
        "HNMO.Web.AdminPanel.Properties.SetupWizardResources",
        typeof(OnboardingQuickHelpCatalog).Assembly);

    private static readonly CultureInfo EnCulture = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi");

    /// <summary>
    /// All Setup Wizard, Quick Help, and Update resource keys introduced by <c>SO-AL-01</c>.
    /// </summary>
    public static IReadOnlyList<string> ResourceKeys { get; } =
    [
        "SetupWizard_CustomNameRequired",
        "SetupWizard_CustomNameTooltip",
        "SetupWizard_DifficultyPresetTooltip",
        "SetupWizard_ShopPresetTooltip",
        "SetupWizard_DefaultSeasonTooltip",
        "SetupWizard_CookieBlockedNotice",
        "SetupWizard_LocalAdminTooltip",
        "SetupWizard_PlayNowWebTitle",
        "SetupWizard_PlayNowWebHint",
        "SetupWizard_CloudflareTunnelTitle",
        "SetupWizard_CloudflareTunnelGuide",
        "SetupWizard_DesktopClientTitle",
        "SetupWizard_SeparateFolderWarning",
        "LauncherQuickHelp_Title",
        "LauncherQuickHelp_StartGuide",
        "LauncherQuickHelp_ShareOnline",
        "LauncherQuickHelp_SeparateFolders",
        "LauncherQuickHelp_SupportFaq",
        "LauncherUpdate_VerifiedReady",
        "LauncherUpdate_AutoRollbackNotice",
    ];

    /// <summary>
    /// Looks up a localized string for <paramref name="key"/> in EN or VI.
    /// </summary>
    public static string GetString(string key, bool isVi)
    {
        var culture = isVi ? ViCulture : EnCulture;
        return ResourceMgr.GetString(key, culture) ?? string.Empty;
    }
}
