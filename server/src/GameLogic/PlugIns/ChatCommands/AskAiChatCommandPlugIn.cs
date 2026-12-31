// <copyright file="AskAiChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic.AiGm;
using HNMO.GameLogic.Properties;
using HNMO.PlugIns;

/// <summary>
/// Configuration for <see cref="AskAiChatCommandPlugIn"/> (defaults fail-closed off).
/// </summary>
public sealed class AskAiChatCommandConfiguration
{
    /// <summary>Gets or sets a value indicating whether the host enabled the <c>/ask</c> AI GM helper.</summary>
    [Display(Name = nameof(PlugInResources.AskAiChatCommandConfiguration_HostEnabled_Name), Description = nameof(PlugInResources.AskAiChatCommandConfiguration_HostEnabled_Description), ResourceType = typeof(PlugInResources))]
    public bool HostEnabled { get; set; }
}

/// <summary>
/// Chat command <c>/ask &lt;question&gt;</c> answering player questions from live server configuration via <see cref="AiGmQaResolver"/>.
/// </summary>
[Guid("8C7E2A41-3B9D-4F12-A560-9E1B4C7D2E05")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AskAiChatCommandPlugIn_Name), Description = nameof(PlugInResources.AskAiChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, CharacterStatus.Normal)]
public sealed class AskAiChatCommandPlugIn
    : IChatCommandPlugIn,
      ISupportCustomConfiguration<AskAiChatCommandConfiguration>,
      ISupportDefaultCustomConfiguration
{
    private const string Command = "/ask";

    /// <inheritdoc />
    public string Key => Command;

    /// <inheritdoc />
    public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public AskAiChatCommandConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new AskAiChatCommandConfiguration();

    /// <summary>Optional Hub feature gate override for tests.</summary>
    internal IHubFeatureGate? FeatureGateOverride { get; set; }

    /// <inheritdoc />
    public async ValueTask HandleCommandAsync(Player player, string command)
    {
        if (player.SelectedCharacter is null)
        {
            return;
        }

        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        var question = command.Length > Command.Length
            ? command[Command.Length..].Trim()
            : string.Empty;

        if (string.IsNullOrWhiteSpace(question))
        {
            await player.ShowBlueMessageAsync(isVi
                ? "Cách dùng: /ask <câu hỏi> (ví dụ: /ask tỉ lệ exp là bao nhiêu?)"
                : "Usage: /ask <question> (e.g. /ask what is the exp rate?)").ConfigureAwait(false);
            return;
        }

        var gate = this.FeatureGateOverride ?? HubFeatureGate.Default;
        var hubEnabled = gate.IsFeatureAllowed(AiGmAssistantPolicy.HubSwitchId);
        var hostEnabled = this.Configuration?.HostEnabled ?? false;
        var policy = AiGmAssistantPolicy.Create(hubEnabled: hubEnabled, hostEnabled: hostEnabled);

        var snapshot = LiveConfigFactExtractor.Extract(player.GameContext.Configuration);
        var language = isVi ? AiGmLanguage.Vietnamese : AiGmLanguage.English;
        var result = new AiGmQaResolver(policy).ResolveBuiltIn(question, snapshot, language);

        foreach (var line in result.Answer.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            await player.ShowBlueMessageAsync(line).ConfigureAwait(false);
        }
    }
}
