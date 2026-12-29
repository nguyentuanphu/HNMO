// <copyright file="HnmoAccountLanguageHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;

/// <summary>Handles <c>C1 F5:6E</c> requests to switch the account's active language between English (<c>en</c>) and Vietnamese (<c>vi</c>).</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoAccountLanguageHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoAccountLanguageHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00003-0000-4000-8000-000000000002")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public sealed class HnmoAccountLanguageHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Sub-code for account language selection (EN/VI).</summary>
    public const byte SubCode = 0x6E;

    private readonly HnmoPacketRateLimiter _limiter = new(6, 1.0);

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 6, 20, this._limiter, out var sender)
            || sender.Account is not { } account)
        {
            return;
        }

        var raw = Encoding.UTF8.GetString(packet.Span[4..]).TrimEnd('\0').Trim();
        if (!HnmoF5HandlerGuards.IsSafeText(raw, 12))
        {
            return;
        }

        var normalized = NormalizeSupportedLanguage(raw);
        if (normalized is null)
        {
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(
                x => x.ShowMessageAsync(
                    sender.GetText("Supported languages: en, vi.", "Ngôn ngữ hỗ trợ: en, vi."),
                    MessageType.BlueNormal)).ConfigureAwait(false);
            return;
        }

        account.LanguageIsoCode = normalized;
        sender.Account = account;
        await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(
            x => x.ShowMessageAsync(
                normalized == "vi" ? "Đã đổi ngôn ngữ sang Tiếng Việt." : "Language changed to English.",
                MessageType.BlueNormal)).ConfigureAwait(false);
    }

    private static string? NormalizeSupportedLanguage(string code)
    {
        if (code.Equals("en", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        if (code.Equals("vi", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("vi-", StringComparison.OrdinalIgnoreCase))
        {
            return "vi";
        }

        return null;
    }
}
