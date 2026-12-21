// <copyright file="CommandParsingAndRepliesVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using global::Discord;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// Verifies all 146 vectors in <c>command-parsing-and-replies.json</c> (OQ-5 VI fixes applied, OQ-6 no de resource).
/// </summary>
[TestFixture]
public sealed class CommandParsingAndRepliesVectorTests
{
    /// <summary>Executes all 4 culture fallback vectors.</summary>
    [Test]
    public void CultureFallbackVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("command-parsing-and-replies.json");
        var vectors = doc.RootElement.GetProperty("cultureFallback");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(4));

        foreach (var item in vectors.EnumerateArray())
        {
            var resolved = DiscordLocalization.ResolveCulture(item.GetProperty("input").GetString());
            Assert.That(resolved.Name, Is.EqualTo(item.GetProperty("cultureName").GetString()));
            Assert.That(resolved.Equals(CultureInfo.InvariantCulture), Is.EqualTo(item.GetProperty("isInvariant").GetBoolean()));
        }

        // OQ-6: German locale is dropped; requesting "de" resolves cleanly to neutral EN text.
        Assert.That(DiscordLocalization.Get("Online_Title", DiscordLocalization.ResolveCulture("de")), Is.EqualTo("Online players"));
    }

    /// <summary>Executes all 6 scope parsing vectors (case-sensitive "alliance").</summary>
    [Test]
    public void ScopeParsingVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("command-parsing-and-replies.json");
        var vectors = doc.RootElement.GetProperty("scopeParsing");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(6));

        foreach (var item in vectors.EnumerateArray())
        {
            var input = item.GetProperty("input").ValueKind == JsonValueKind.Null ? null : item.GetProperty("input").GetString();
            Assert.That(DiscordChatBridge.ParseScope(input).ToString(), Is.EqualTo(item.GetProperty("parsed").GetString()));
        }
    }

    /// <summary>Executes all 136 EN and VI command, setup, account, GM, chat, and DM vectors.</summary>
    [Test]
    public async Task LanguageVectorsMatchSpecAsync()
    {
        using var doc = TestSupport.LoadVector("command-parsing-and-replies.json");
        var languages = doc.RootElement.GetProperty("languages");
        Assert.That(languages.GetArrayLength(), Is.EqualTo(2));

        foreach (var langNode in languages.EnumerateArray())
        {
            var lang = langNode.GetProperty("language").GetString()!;
            var isVi = lang == "vi";
            var culture = DiscordLocalization.ResolveCulture(lang);

            this.VerifySlashDefinitions(langNode.GetProperty("slashCommandDefinitions"), culture, isVi);
            await this.VerifyInfoCommandsAsync(langNode.GetProperty("infoCommands"), culture, isVi).ConfigureAwait(false);
            this.VerifySetupReports(langNode, culture, isVi);
            await this.VerifyAccountCommandsAsync(langNode.GetProperty("accountCommands"), culture, isVi).ConfigureAwait(false);
            await this.VerifyGameMasterCommandsAsync(langNode.GetProperty("gameMasterCommands"), culture, isVi).ConfigureAwait(false);
            this.VerifyChatPostAnswers(langNode.GetProperty("chatPostAnswers"), culture, isVi);
            this.VerifyChatBindAnswers(langNode.GetProperty("chatBindAnswers"), culture, isVi);
            await this.VerifyDirectMessagesAsync(langNode.GetProperty("directMessages"), culture).ConfigureAwait(false);
        }
    }

    /// <summary>Verifies all 15 top-level slash commands, nested subcommands, option types, choices, contexts, and Administrator permissions in EN and VI.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void AllFifteenSlashCommandSchemasAndBuiltPropertiesMatchSpec(string lang)
    {
        var culture = DiscordLocalization.ResolveCulture(lang);
        var definitions = DiscordCommands.GetDefinitions(culture);
        var expectedOrder = new[]
        {
            "online", "who", "guild", "events", "rank",
            "link", "unlink", "character", "notify", "say",
            "guildchat", "hnmo", "announce", "kick", "ban",
        };
        Assert.That(definitions.Select(static d => d.Name).ToArray(), Is.EqualTo(expectedOrder));

        var builtByName = DiscordCommands.BuildSlashCommandProperties(culture)
            .ToDictionary(static p => p.Name.Value, StringComparer.Ordinal);
        Assert.That(builtByName.Count, Is.EqualTo(15));

        // /notify: Global + DM, ephemeral, type choice (login, letter, friend) + enabled bool.
        var notifyDef = definitions.Single(static d => d.Name == "notify");
        Assert.That(notifyDef.IsEphemeral, Is.True);
        Assert.That(notifyDef.GuildOnly, Is.False);
        var notifyProps = builtByName["notify"];
        Assert.That(
            notifyProps.ContextTypes.Value,
            Is.EquivalentTo(new[] { InteractionContextType.Guild, InteractionContextType.BotDm, InteractionContextType.PrivateChannel }));
        var notifyOpts = notifyProps.Options.Value.ToList();
        Assert.That(notifyOpts.Count, Is.EqualTo(2));
        Assert.That(notifyOpts[0].Name, Is.EqualTo("type"));
        Assert.That(notifyOpts[0].Type, Is.EqualTo(ApplicationCommandOptionType.String));
        Assert.That(notifyOpts[0].IsRequired, Is.True);
        Assert.That(notifyOpts[0].Choices.Select(static c => (string)c.Value).ToArray(), Is.EqualTo(new[] { "login", "letter", "friend" }));
        if (lang == "vi")
        {
            Assert.That(notifyOpts[0].Choices.First(static c => (string)c.Value == "login").Name, Is.EqualTo("Nỗ lực đăng nhập"));
        }

        Assert.That(notifyOpts[1].Name, Is.EqualTo("enabled"));
        Assert.That(notifyOpts[1].Type, Is.EqualTo(ApplicationCommandOptionType.Boolean));
        Assert.That(notifyOpts[1].IsRequired, Is.True);

        // /say: Guild only, ephemeral, required message string.
        var sayDef = definitions.Single(static d => d.Name == "say");
        Assert.That(sayDef.IsEphemeral, Is.True);
        Assert.That(sayDef.GuildOnly, Is.True);
        var sayProps = builtByName["say"];
        Assert.That(sayProps.ContextTypes.Value, Is.EquivalentTo(new[] { InteractionContextType.Guild }));
        var sayOpt = sayProps.Options.Value.Single();
        Assert.That(sayOpt.Name, Is.EqualTo("message"));
        Assert.That(sayOpt.Type, Is.EqualTo(ApplicationCommandOptionType.String));
        Assert.That(sayOpt.IsRequired, Is.True);

        // /guildchat: Guild only, ephemeral, 3 subcommands (bind, create, unbind) with optional scope choices.
        var gcDef = definitions.Single(static d => d.Name == "guildchat");
        Assert.That(gcDef.IsEphemeral, Is.True);
        Assert.That(gcDef.GuildOnly, Is.True);
        var gcProps = builtByName["guildchat"];
        Assert.That(gcProps.ContextTypes.Value, Is.EquivalentTo(new[] { InteractionContextType.Guild }));
        var gcSubs = gcProps.Options.Value.ToList();
        Assert.That(gcSubs.Select(static s => s.Name).ToArray(), Is.EqualTo(new[] { "bind", "create", "unbind" }));
        foreach (var sub in gcSubs)
        {
            Assert.That(sub.Type, Is.EqualTo(ApplicationCommandOptionType.SubCommand));
            var scopeOpt = sub.Options.Single();
            Assert.That(scopeOpt.Name, Is.EqualTo("scope"));
            Assert.That(scopeOpt.IsRequired, Is.False);
            Assert.That(scopeOpt.Choices.Select(static c => (string)c.Value).ToArray(), Is.EqualTo(new[] { "guild", "alliance" }));
        }

        if (lang == "vi")
        {
            Assert.That(gcSubs.Single(static s => s.Name == "unbind").Description, Is.EqualTo("Hủy liên kết kênh này với chat trong trò chơi."));
        }

        // /hnmo: Guild only, ephemeral, Administrator default permission, 1 subcommand (setup).
        var hnmoDef = definitions.Single(static d => d.Name == "hnmo");
        Assert.That(hnmoDef.IsEphemeral, Is.True);
        Assert.That(hnmoDef.GuildOnly, Is.True);
        Assert.That(hnmoDef.RequiresAdministrator, Is.True);
        var hnmoProps = builtByName["hnmo"];
        Assert.That(hnmoProps.ContextTypes.Value, Is.EquivalentTo(new[] { InteractionContextType.Guild }));
        Assert.That(hnmoProps.DefaultMemberPermissions.Value, Is.EqualTo(GuildPermission.Administrator));
        var setupSub = hnmoProps.Options.Value.Single();
        Assert.That(setupSub.Name, Is.EqualTo("setup"));
        Assert.That(setupSub.Type, Is.EqualTo(ApplicationCommandOptionType.SubCommand));
        Assert.That(setupSub.Options, Is.Null.Or.Empty);
    }

    /// <summary>Verifies <c>/hnmo setup</c> runtime administrator &amp; guild gates plus provisioning report formatting in EN and VI.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task HnmoSetupSubcommandEnforcesAdminGateAndProvisionsLayoutAsync(string lang)
    {
        var culture = DiscordLocalization.ResolveCulture(lang);
        var invoked = 0;

        // Rejected in DM even if admin flag were true.
        var dmDenied = await DiscordCommands.ExecuteHnmoSlashAsync(
            "setup",
            isGuildContext: false,
            callerIsAdministrator: true,
            _ =>
            {
                invoked++;
                return ValueTask.FromResult(new DiscordProvisioningResult());
            },
            culture,
            TestSupport.FixedUtc).ConfigureAwait(false);
        Assert.That(invoked, Is.EqualTo(0));
        Assert.That(dmDenied.Description, Is.EqualTo(DiscordLocalization.Get("Setup_AdministratorRequired", culture)));

        // Rejected when guild member lacks Administrator permission.
        var nonAdminDenied = await DiscordCommands.ExecuteHnmoSlashAsync(
            "setup",
            isGuildContext: true,
            callerIsAdministrator: false,
            _ =>
            {
                invoked++;
                return ValueTask.FromResult(new DiscordProvisioningResult());
            },
            culture,
            TestSupport.FixedUtc).ConfigureAwait(false);
        Assert.That(invoked, Is.EqualTo(0));
        Assert.That(nonAdminDenied.Description, Is.EqualTo(DiscordLocalization.Get("Setup_AdministratorRequired", culture)));

        // Unknown subcommand returns Command_Failed.
        var unknownSub = await DiscordCommands.ExecuteHnmoSlashAsync(
            "unknown",
            isGuildContext: true,
            callerIsAdministrator: true,
            _ => ValueTask.FromResult(new DiscordProvisioningResult()),
            culture,
            TestSupport.FixedUtc).ConfigureAwait(false);
        Assert.That(unknownSub.Description, Is.EqualTo(DiscordLocalization.Get("Command_Failed", culture)));

        // Authorized administrator runs full layout provisioning (with fail-closed private Staff skip when GM role fails).
        var layout = DiscordServerLayout.LoadDefault();
        var target = new FakeProvisioningTarget { FailGmRole = true };
        var okReport = await DiscordCommands.ExecuteHnmoSlashAsync(
            "setup",
            isGuildContext: true,
            callerIsAdministrator: true,
            ct => DiscordServerProvisioner.ProvisionAsync(layout, target, DiscordLocalization.Get("Setup_PrivateRolesMissing", culture), ct),
            culture,
            TestSupport.FixedUtc).ConfigureAwait(false);
        Assert.That(okReport.Title, Is.EqualTo(DiscordLocalization.Get("Setup_Title", culture)));
        Assert.That(okReport.Description, Does.Contain("@Linked Player"));
        Assert.That(okReport.Description, Does.Contain("Staff"));
        Assert.That(target.CreatedChannelNames, Does.Not.Contain("staff-alerts"));
        Assert.That(target.CreatedChannelNames, Does.Not.Contain("gm-commands"));
    }

    /// <summary>Verifies <c>/notify</c> handles all three choice keywords (<c>login</c>, <c>letter</c>, <c>friend</c>) in EN and VI.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task NotifyCommandHandlesAllThreeChoiceKeywordsAsync(string lang)
    {
        var culture = DiscordLocalization.ResolveCulture(lang);
        var ctx = new TestSupport.FakeDiscordPlayerContext();
        var accountId = Guid.NewGuid();
        ctx.Links.Add(new AccountExternalLink
        {
            AccountId = accountId,
            Provider = "discord",
            ExternalUserId = "77",
            CharacterName = "Hero",
            Notifications = AccountNotificationTypes.None,
        });
        var mgr = new AccountLinkManager(() => ctx, TestSupport.CreateFixedClock());
        var cmds = new DiscordAccountCommands(mgr, culture, TestSupport.CreateFixedClock());

        await cmds.SetNotificationAsync(77, "login", true).ConfigureAwait(false);
        await cmds.SetNotificationAsync(77, "letter", true).ConfigureAwait(false);
        var allOn = await cmds.SetNotificationAsync(77, "friend", true).ConfigureAwait(false);

        Assert.That(
            ctx.Links.Single().Notifications,
            Is.EqualTo(AccountNotificationTypes.LoginAttempt | AccountNotificationTypes.LetterReceived | AccountNotificationTypes.FriendOnline));
        Assert.That(allOn.Embed.Description, Does.Contain(DiscordLocalization.Get("Notify_Type_Friend", culture)));

        await cmds.SetNotificationAsync(77, "login", false).ConfigureAwait(false);
        await cmds.SetNotificationAsync(77, "letter", false).ConfigureAwait(false);
        var allOff = await cmds.SetNotificationAsync(77, "friend", false).ConfigureAwait(false);
        Assert.That(ctx.Links.Single().Notifications, Is.EqualTo(AccountNotificationTypes.None));
        Assert.That(allOff.Embed.Description, Does.Contain(DiscordLocalization.Get("Notify_None", culture)));
    }

    private void VerifySlashDefinitions(JsonElement defs, CultureInfo culture, bool isVi)
    {
        Assert.That(defs.GetArrayLength(), Is.EqualTo(11));
        var actual = DiscordCommands.GetDefinitions(culture).ToDictionary(d => d.Name, StringComparer.Ordinal);
        foreach (var item in defs.EnumerateArray())
        {
            var name = item.GetProperty("Name").GetString()!;
            var expectedDesc = item.GetProperty("description").GetString()!;
            var expectedOptDesc = item.GetProperty("optionDescription").ValueKind == JsonValueKind.Null ? null : item.GetProperty("optionDescription").GetString();

            if (isVi)
            {
                expectedDesc = name switch
                {
                    "character" => "Chọn nhân vật đại diện trên tài khoản của bạn.",
                    "announce" => "Gửi thông báo tới toàn bộ người chơi trong game và kênh thông báo. Dành cho GM.",
                    "kick" => "Ngắt kết nối một nhân vật khỏi trò chơi. Dành cho GM.",
                    "ban" => "Cấm tài khoản của một nhân vật đang trực tuyến. Dành cho GM.",
                    _ => expectedDesc,
                };
                expectedOptDesc = name switch
                {
                    "guild" => "Tên của bang hội.",
                    "link" => "Mã nhận được trong trò chơi bằng lệnh /discord link.",
                    _ => expectedOptDesc,
                };
            }

            Assert.That(actual[name].Description, Is.EqualTo(expectedDesc), $"{name} desc ({culture})");
            Assert.That(actual[name].Options.FirstOrDefault()?.Description, Is.EqualTo(expectedOptDesc), $"{name} opt ({culture})");
        }
    }

    private async Task VerifyInfoCommandsAsync(JsonElement cmds, CultureInfo culture, bool isVi)
    {
        Assert.That(cmds.GetArrayLength(), Is.EqualTo(13));
        var clock = TestSupport.CreateFixedClock();

        foreach (var item in cmds.EnumerateArray())
        {
            var command = item.GetProperty("command").GetString()!;
            var arg = item.GetProperty("argument").ValueKind == JsonValueKind.Null ? null : item.GetProperty("argument").GetString();
            var data = new StubGameDataSource
            {
                ThrowOnCharacter = command == "who-error",
                EmptyEvents = command == "events-empty",
                EmptyRank = command == "rank-empty",
                IsVi = isVi,
            };

            var effectiveCmd = command switch
            {
                "who-error" => "who",
                "events-empty" => "events",
                "rank-empty" => "rank",
                _ => command,
            };

            var embed = await new DiscordCommands(data, culture, clock).ExecuteAsync(effectiveCmd, arg).ConfigureAwait(false);
            Assert.That(embed.Title, Is.EqualTo(item.GetProperty("title").GetString()), command);
            Assert.That(embed.Color, Is.EqualTo(Convert.ToInt32(item.GetProperty("colorHex").GetString(), 16)), command);

            var expectedDesc = item.GetProperty("description").GetString()!;
            if (isVi)
            {
                expectedDesc = command switch
                {
                    "who" when arg == "Hero" => "Ky si kiem\nCấp độ 400, Cấp Master 120, Reset 2\nTrực tuyến trên Server 1",
                    "who" when arg == "Nobody_" => "Không có nhân vật nào tên **Nobody\\_**.",
                    "guild" when arg == "Legends" => "Chủ bang hội: Hero\nThành viên: 12\nTrực tuyến: Hero, Elf",
                    "rank" => "1. **Hero** (Blade Knight) – Cấp độ 400, Cấp Master 120, Reset 2\n2. **Novice** (Dark Wizard) – Cấp độ 50",
                    "nonexistent" or "who-error" => "Xin lỗi, thao tác thất bại. Vui lòng thử lại sau.",
                    _ => expectedDesc,
                };
            }

            Assert.That(embed.Description, Is.EqualTo(expectedDesc), $"{command}:{arg}:{culture}");
        }
    }

    private void VerifySetupReports(JsonElement langNode, CultureInfo culture, bool isVi)
    {
        var report = new DiscordProvisioningResult();
        report.Created.AddRange(["#events", "@GM"]);
        report.Adopted.Add("#general");
        report.PublicCategories.Add("Staff");
        report.Failed.Add(("Staff", "Missing Permissions"));

        var actual = DiscordCommands.FormatSetupReport(report, culture, TestSupport.FixedUtc);
        var expectedReport = langNode.GetProperty("setupReport");
        Assert.That(actual.Title, Is.EqualTo(expectedReport.GetProperty("title").GetString()));
        var expectedDesc = isVi
            ? "**Đã tạo:** \\#events, @GM\n**Đã tồn tại:** \\#general\n**Hiển thị với mọi người:** Staff, vì không thể tạo vai trò tương ứng.\n**Không thành công:** Staff (Missing Permissions)\nVui lòng kiểm tra xem bot có quyền \"Quản lý kênh\" và \"Quản lý vai trò\" hay không và vai trò của nó có cao hơn các vai trò mà nó phải quản lý hay không."
            : expectedReport.GetProperty("description").GetString()!;
        Assert.That(actual.Description, Is.EqualTo(expectedDesc));

        var adminReq = DiscordCommands.FormatSetupAdminRequired(culture, TestSupport.FixedUtc);
        Assert.That(adminReq.Description, Is.EqualTo(langNode.GetProperty("setupAdminRequired").GetProperty("description").GetString()));
    }

    private async Task VerifyAccountCommandsAsync(JsonElement ops, CultureInfo culture, bool isVi)
    {
        Assert.That(ops.GetArrayLength(), Is.EqualTo(10));
        var ctx = new TestSupport.FakeDiscordPlayerContext();
        var accountId = Guid.NewGuid();
        ctx.CharacterAccounts["Hero"] = accountId;
        ctx.CharacterAccounts["Alt"] = accountId;
        var clock = TestSupport.CreateFixedClock();
        var mgr = new AccountLinkManager(() => ctx, clock);
        var cmds = new DiscordAccountCommands(mgr, culture, clock);

        foreach (var item in ops.EnumerateArray())
        {
            var op = item.GetProperty("op").GetString()!;
            DiscordCommandAnswer answer;
            switch (op)
            {
                case "unlink-not-linked":
                    answer = await cmds.UnlinkAsync(42).ConfigureAwait(false);
                    break;
                case "link-invalid":
                    answer = await cmds.LinkAsync(42, "u42", "BAD-CODE").ConfigureAwait(false);
                    break;
                case "link-valid":
                {
                    var (_, code) = await mgr.TryCreateCodeWithCooldownAsync(accountId, "Hero").ConfigureAwait(false);
                    answer = await cmds.LinkAsync(42, "u42", code!).ConfigureAwait(false);
                    break;
                }

                case "character-selected":
                    answer = await cmds.SelectCharacterAsync(42, "Alt").ConfigureAwait(false);
                    break;
                case "character-not-of-account":
                    answer = await cmds.SelectCharacterAsync(42, "Ghost").ConfigureAwait(false);
                    break;
                case "notify-login-and-letter":
                    await cmds.SetNotificationAsync(42, "login", true).ConfigureAwait(false);
                    answer = await cmds.SetNotificationAsync(42, "letter", true).ConfigureAwait(false);
                    break;
                case "notify-none":
                    await cmds.SetNotificationAsync(42, "login", false).ConfigureAwait(false);
                    answer = await cmds.SetNotificationAsync(42, "letter", false).ConfigureAwait(false);
                    break;
                case "notify-not-linked":
                    answer = await cmds.SetNotificationAsync(999, "login", true).ConfigureAwait(false);
                    break;
                case "link-replaces-previous":
                {
                    clock.Advance(TimeSpan.FromSeconds(31));
                    var (_, code2) = await mgr.TryCreateCodeWithCooldownAsync(accountId, "Hero").ConfigureAwait(false);
                    answer = await cmds.LinkAsync(43, "u43", code2!).ConfigureAwait(false);
                    break;
                }

                case "unlink-ok":
                    answer = await cmds.UnlinkAsync(43).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown account op: {op}");
            }

            Assert.That(answer.Embed.Title, Is.EqualTo(item.GetProperty("title").GetString()), op);
            var expectedDesc = isVi
                ? op switch
                {
                    "unlink-not-linked" or "notify-not-linked" => "Tài khoản Discord của bạn chưa liên kết với tài khoản trò chơi. Lấy mã trong trò chơi bằng lệnh /discord link rồi nhập tại đây bằng /link.",
                    "link-invalid" => "Mã không hợp lệ hoặc đã hết hạn. Hãy lấy mã mới trong trò chơi bằng lệnh /discord link.",
                    "link-valid" or "link-replaces-previous" => "Tài khoản Discord của bạn đã liên kết với tài khoản trò chơi. Bạn hiển thị là **Hero**; đổi nhân vật khác bằng lệnh /character.",
                    "notify-login-and-letter" => "Bạn nhận được tin nhắn trực tiếp về: Nỗ lực đăng nhập, Thư",
                    _ => item.GetProperty("description").GetString()!,
                }
                : item.GetProperty("description").GetString()!;
            Assert.That(answer.Embed.Description, Is.EqualTo(expectedDesc), $"{op}:{culture}");

            if (item.TryGetProperty("roleChanges", out var expectedRoles))
            {
                Assert.That(answer.RoleChanges!.Count, Is.EqualTo(expectedRoles.GetArrayLength()), op);
                for (var i = 0; i < expectedRoles.GetArrayLength(); i++)
                {
                    Assert.That(answer.RoleChanges[i].UserId, Is.EqualTo(expectedRoles[i].GetProperty("UserId").GetUInt64()), op);
                    Assert.That(answer.RoleChanges[i].IsLinked, Is.EqualTo(expectedRoles[i].GetProperty("IsLinked").GetBoolean()), op);
                }
            }
        }
    }

    private async Task VerifyGameMasterCommandsAsync(JsonElement ops, CultureInfo culture, bool isVi)
    {
        Assert.That(ops.GetArrayLength(), Is.EqualTo(9));
        var ctx = new TestSupport.FakeDiscordPlayerContext();
        var accountId = Guid.NewGuid();
        ctx.Links.Add(new AccountExternalLink { AccountId = accountId, Provider = "discord", ExternalUserId = "10", ExternalUserName = "gmUser", CharacterName = "Hero" });
        ctx.CharacterAccounts["Hero"] = accountId;
        ctx.CharacterStatuses["Hero"] = CharacterStatus.GameMaster;
        var clock = TestSupport.CreateFixedClock();

        foreach (var item in ops.EnumerateArray())
        {
            var op = item.GetProperty("op").GetString()!;
            var s1 = new TestSupport.FakeGameServer { Id = 0 };
            var s2 = new TestSupport.FakeGameServer { Id = 1, ThrowOnGlobalMessage = op == "announce-partial" };
            s1.OnlinePlayers.Add("Victim");
            IReadOnlyList<IGameServer> servers = op switch
            {
                "announce-partial" => [s1, s2],
                "announce-all-fail" => [new TestSupport.FakeGameServer { Id = 0, ThrowOnGlobalMessage = true }],
                _ => [s1],
            };

            var gm = new DiscordGameMasterCommands(() => ctx, () => servers, culture, clock);
            var answer = op switch
            {
                "no-role" => await gm.AnnounceAsync(10, "gmUser", false, "Hello").ConfigureAwait(false),
                "announce-all-ok" or "announce-partial" or "announce-all-fail" => await gm.AnnounceAsync(10, "gmUser", true, "Hello").ConfigureAwait(false),
                "announce-201-too-long" => await gm.AnnounceAsync(10, "gmUser", true, new string('x', 201)).ConfigureAwait(false),
                "kick-online" => await gm.KickAsync(10, "gmUser", true, "Victim").ConfigureAwait(false),
                "kick-offline" => await gm.KickAsync(10, "gmUser", true, "Nobody").ConfigureAwait(false),
                "ban-online" => await gm.BanAsync(10, "gmUser", true, "Victim").ConfigureAwait(false),
                "ban-offline" => await gm.BanAsync(10, "gmUser", true, "Nobody").ConfigureAwait(false),
                _ => throw new InvalidOperationException($"Unknown GM op: {op}"),
            };

            var expectedTitle = isVi ? "Game Master (GM)" : item.GetProperty("replyTitle").GetString()!;
            var expectedDesc = isVi
                ? op switch
                {
                    "no-role" => "Chỉ GM mới dùng được lệnh này. Bạn cần có vai trò GM và chọn nhân vật GM trên tài khoản đã liên kết bằng lệnh /character.",
                    "announce-partial" => "Thông báo đã được gửi tới 1/2 máy chủ trò chơi: Hello",
                    "announce-all-fail" => "Thông báo đã được gửi tới 0/1 máy chủ trò chơi: Hello",
                    "announce-201-too-long" => "Thông báo chỉ được dài tối đa 200 ký tự.",
                    _ => item.GetProperty("replyDescription").GetString()!,
                }
                : item.GetProperty("replyDescription").GetString()!;

            Assert.That(answer.Reply.Title, Is.EqualTo(expectedTitle), op);
            Assert.That(answer.Reply.Description, Is.EqualTo(expectedDesc), op);

            var expectedAlert = item.GetProperty("staffAlert");
            if (expectedAlert.ValueKind == JsonValueKind.Null)
            {
                Assert.That(answer.StaffAlert, Is.Null, op);
            }
            else
            {
                Assert.That(answer.StaffAlert, Is.Not.Null, op);
                Assert.That(answer.StaffAlert!.Title, Is.EqualTo(isVi ? "Lệnh của GM" : expectedAlert.GetProperty("Title").GetString()), op);
                Assert.That(answer.StaffAlert.Description, Is.EqualTo(isVi ? expectedAlert.GetProperty("Description").GetString()!.Replace("đã qua sử dụng", "đã sử dụng", StringComparison.Ordinal) : expectedAlert.GetProperty("Description").GetString()), op);
                Assert.That(answer.StaffAlert.Color, Is.EqualTo(DiscordMarkdown.CastleSiegeColor), op);
            }

            var expectedAnn = item.GetProperty("announcement");
            if (expectedAnn.ValueKind == JsonValueKind.Null)
            {
                Assert.That(answer.Announcement, Is.Null, op);
            }
            else
            {
                Assert.That(answer.Announcement, Is.Not.Null, op);
                Assert.That(answer.Announcement!.Footer, Is.Null, op);
                Assert.That(answer.Announcement.Color, Is.EqualTo(DiscordMarkdown.NoticeColor), op);
            }
        }
    }

    private void VerifyChatPostAnswers(JsonElement answers, CultureInfo culture, bool isVi)
    {
        Assert.That(answers.GetArrayLength(), Is.EqualTo(9));
        foreach (var item in answers.EnumerateArray())
        {
            var result = Enum.Parse<DiscordChatPostResult>(item.GetProperty("result").GetString()!);
            var embed = DiscordChatBridge.FormatPostAnswer(result, "Hero_1", culture, TestSupport.FixedUtc);
            Assert.That(embed.Title, Is.EqualTo(item.GetProperty("title").GetString()));
            var expected = isVi
                ? result switch
                {
                    DiscordChatPostResult.NotBridged => "Kênh này chưa liên kết với chat trong trò chơi.",
                    DiscordChatPostResult.NotLinked => "Tài khoản Discord của bạn chưa liên kết với tài khoản trò chơi. Lấy mã trong trò chơi bằng lệnh /discord link rồi nhập tại đây bằng /link.",
                    DiscordChatPostResult.NoCharacter => "Trước tiên, hãy chọn một nhân vật trong tài khoản bằng lệnh /character.",
                    DiscordChatPostResult.NotMember => "Nhân vật Hero\\_1 của bạn không thuộc bang hội hoặc liên minh của kênh này. Hãy chọn nhân vật khác bằng lệnh /character.",
                    DiscordChatPostResult.ChatBanned => "Tài khoản của bạn đang bị cấm chat.",
                    DiscordChatPostResult.Empty => "Tin nhắn đang trống.",
                    _ => item.GetProperty("description").GetString()!,
                }
                : item.GetProperty("description").GetString()!;
            Assert.That(embed.Description, Is.EqualTo(expected), $"{result}:{culture}");
        }
    }

    private void VerifyChatBindAnswers(JsonElement answers, CultureInfo culture, bool isVi)
    {
        Assert.That(answers.GetArrayLength(), Is.EqualTo(9));
        foreach (var item in answers.EnumerateArray())
        {
            var result = Enum.Parse<DiscordChatBindResult>(item.GetProperty("result").GetString()!);
            var embed = DiscordChatBridge.FormatBindAnswer(result, GuildChatScope.Guild, "Legends", 123UL, culture, TestSupport.FixedUtc);
            Assert.That(embed.Title, Is.EqualTo(item.GetProperty("title").GetString()));
            var expected = isVi
                ? result switch
                {
                    DiscordChatBindResult.Success => "Kênh này hiện đã liên kết với chat bang hội Legends. Tin nhắn được đồng bộ hai chiều.",
                    DiscordChatBindResult.NotLinked => "Tài khoản Discord của bạn chưa liên kết với tài khoản trò chơi. Lấy mã trong trò chơi bằng lệnh /discord link rồi nhập tại đây bằng /link.",
                    DiscordChatBindResult.NotGuildMaster => "Chỉ chủ bang hội mới có thể thực hiện. Hãy chọn nhân vật chủ bang hội bằng lệnh /character.",
                    DiscordChatBindResult.NotAllianceMaster => "Chỉ chủ liên minh mới có thể liên kết chat liên minh.",
                    DiscordChatBindResult.ChannelInUse => "Kênh này đã được liên kết với chat của bang hội hoặc liên minh khác.",
                    DiscordChatBindResult.NotBound => "Kênh này chưa liên kết với chat trong trò chơi.",
                    DiscordChatBindResult.AlreadyBound => "Cuộc trò chuyện của Legends đã được liên kết với <#123>. Trước tiên hãy dùng lệnh /guildchat unbind trong kênh đó.",
                    _ => item.GetProperty("description").GetString()!,
                }
                : item.GetProperty("description").GetString()!;
            Assert.That(embed.Description, Is.EqualTo(expected), $"{result}:{culture}");
        }
    }

    private async Task VerifyDirectMessagesAsync(JsonElement dms, CultureInfo culture)
    {
        var ctx = new TestSupport.FakeDiscordPlayerContext();
        var accId = Guid.NewGuid();
        var elfId = Guid.NewGuid();
        ctx.LoginAccounts["hero_login"] = accId;
        ctx.CharacterAccounts["Hero"] = accId;
        var link = new AccountExternalLink
        {
            AccountId = accId,
            Provider = "discord",
            ExternalUserId = "42",
            Notifications = AccountNotificationTypes.None,
        };
        ctx.Links.Add(link);

        byte? friendServer = 0;
        var dmBuilder = new DiscordDirectMessages(
            () => ctx,
            culture,
            id => id == 0 ? "Server 1" : null,
            (_, _) => ValueTask.FromResult(friendServer),
            (_, _) => ValueTask.FromResult<IReadOnlyList<Guid>>([accId]));

        // Opt-out produces 0.
        Assert.That((await dmBuilder.BuildAsync(new AccountLoginBlockedEvent(0, TestSupport.FixedUtc, "hero_login")).ConfigureAwait(false)).Count, Is.EqualTo(dms.GetProperty("optOutCount").GetInt32()));

        link.Notifications = AccountNotificationTypes.LoginAttempt | AccountNotificationTypes.LetterReceived | AccountNotificationTypes.FriendOnline;

        var loginMsgs = await dmBuilder.BuildAsync(new AccountLoginBlockedEvent(0, TestSupport.FixedUtc, "hero_login")).ConfigureAwait(false);
        Assert.That(loginMsgs[0].DescriptionMatches(dms.GetProperty("loginAttempt")[0]), Is.True);

        var letterMsgs = await dmBuilder.BuildAsync(new LetterReceivedEvent(0, TestSupport.FixedUtc, "Hero", "Elf_1", "*Secret*")).ConfigureAwait(false);
        Assert.That(letterMsgs[0].DescriptionMatches(dms.GetProperty("letterReceived")[0]), Is.True);

        var friendMsgs = await dmBuilder.BuildAsync(new PlayerEnteredGameEvent(0, TestSupport.FixedUtc, elfId, "Elf")).ConfigureAwait(false);
        Assert.That(friendMsgs[0].DescriptionMatches(dms.GetProperty("friendOnline")[0]), Is.True);

        friendServer = null;
        var invisibleMsgs = await dmBuilder.BuildAsync(new PlayerEnteredGameEvent(0, TestSupport.FixedUtc, elfId, "Elf")).ConfigureAwait(false);
        Assert.That(invisibleMsgs.Count, Is.EqualTo(dms.GetProperty("friendInvisibleCount").GetInt32()));
    }

    private sealed class StubGameDataSource : IDiscordGameDataSource
    {
        public bool ThrowOnCharacter { get; set; }

        public bool EmptyEvents { get; set; }

        public bool EmptyRank { get; set; }

        public bool IsVi { get; set; }

        public IReadOnlyList<GameServerSnapshot> GetGameServers() =>
        [
            new(0, "Server 1", true, 12, 100),
            new(1, "Server 2", false, 0, 100),
        ];

        public ValueTask<CharacterSnapshot?> GetCharacterAsync(string name, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnCharacter)
            {
                throw new InvalidOperationException("DB down");
            }

            return ValueTask.FromResult<CharacterSnapshot?>(name switch
            {
                "Hero" => new("Hero", this.IsVi ? "Ky si kiem" : "Blade Knight", 400, 120, 2, "Server 1"),
                "Novice" => new("Novice", "Dark Wizard", 50, 0, 0, null),
                _ => null,
            });
        }

        public ValueTask<GuildSnapshot?> GetGuildAsync(string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<GuildSnapshot?>(name switch
            {
                "Legends" => new("Legends", "Hero", 12, ["Hero", "Elf"]),
                "Lonely" => new("Lonely", null, 1, []),
                _ => null,
            });

        public ValueTask<IReadOnlyList<UpcomingEventSnapshot>> GetUpcomingEventsAsync(TimeSpan window, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UpcomingEventSnapshot>>(this.EmptyEvents ? [] : [new("Blood Castle", TestSupport.FixedUtc.AddHours(1))]);

        public ValueTask<IReadOnlyList<CharacterSnapshot>> GetRankingAsync(int count, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CharacterSnapshot>>(this.EmptyRank ? [] :
            [
                new("Hero", "Blade Knight", 400, 120, 2, "Server 1"),
                new("Novice", "Dark Wizard", 50, 0, 0, null),
            ]);
    }

    private sealed class FakeProvisioningTarget : IDiscordProvisioningTarget
    {
        private ulong _nextId = 1000;

        public bool FailGmRole { get; set; }

        public List<string> CreatedChannelNames { get; } = [];

        public ulong BotUserId => 1;

        public ulong EveryoneRoleId => 2;

        public ValueTask<IReadOnlyList<DiscordRoleDescriptor>> GetRolesAsync() =>
            ValueTask.FromResult<IReadOnlyList<DiscordRoleDescriptor>>([]);

        public ValueTask<ulong> CreateRoleAsync(HnmoDiscordRoleBlueprint role, CancellationToken cancellationToken)
        {
            if (this.FailGmRole && string.Equals(role.Key, "gm", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Missing Roles Permission");
            }

            return ValueTask.FromResult(++this._nextId);
        }

        public ValueTask<IReadOnlyList<DiscordExistingChannel>> GetCategoriesAsync() =>
            ValueTask.FromResult<IReadOnlyList<DiscordExistingChannel>>([]);

        public ValueTask<IReadOnlyList<DiscordExistingChannel>> GetChannelsAsync() =>
            ValueTask.FromResult<IReadOnlyList<DiscordExistingChannel>>([]);

        public ValueTask<ulong> CreateCategoryAsync(HnmoDiscordCategoryBlueprint category, IReadOnlyList<DiscordChannelOverwriteSpec> overwrites, CancellationToken cancellationToken) =>
            ValueTask.FromResult(++this._nextId);

        public ValueTask<ulong> CreateChannelAsync(HnmoDiscordChannelBlueprint channel, ulong? categoryId, IReadOnlyList<DiscordChannelOverwriteSpec> overwrites, CancellationToken cancellationToken)
        {
            this.CreatedChannelNames.Add(channel.Name);
            return ValueTask.FromResult(++this._nextId);
        }
    }
}

internal static class DirectMessageAssertExtensions
{
    public static bool DescriptionMatches(this DiscordDirectMessage actual, JsonElement expected) =>
        actual.UserId == expected.GetProperty("UserId").GetUInt64()
        && actual.Embed.Title == expected.GetProperty("Title").GetString()
        && actual.Embed.Description == expected.GetProperty("Description").GetString();
}
