// <copyright file="LocalizeEventNoticesUpdatePlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests for <see cref="LocalizeEventNoticesUpdatePlugInSeason6"/> and <see cref="LocalizeEventNoticesUpdatePlugIn097d"/>.
/// </summary>
[TestFixture]
public class LocalizeEventNoticesUpdatePlugInTests
{
    /// <summary>
    /// Verifies that untouched English event notices (including Kanturu with $id/$ref and ServerAnnouncements
    /// with $id/$values) gain Vietnamese translations while host-customized texts are untouched.
    /// </summary>
    [Test]
    public async ValueTask ExistingUntouchedNoticesGainVietnameseAndKeepCustomizedAndPreserveReferencesAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var gameConfig = context.CreateNew<GameConfiguration>();

        var chaosConfig = context.CreateNew<PlugInConfiguration>();
        chaosConfig.TypeId = typeof(ChaosCastleStartPlugIn).GUID;
        chaosConfig.CustomConfiguration = """{"EntranceOpenedMessage":"Chaos Castle entrance is open and closes in {0} minute(s).","EntranceClosedMessage":"Custom closed message"}""";
        gameConfig.PlugInConfigurations.Add(chaosConfig);

        var kanturuConfig = context.CreateNew<PlugInConfiguration>();
        kanturuConfig.TypeId = typeof(KanturuStartPlugIn).GUID;
        kanturuConfig.CustomConfiguration = """{"$id":"1","EntranceOpenedMessage":"Kanturu Refinery Tower entrance is open and closes in {0} minute(s).","EntranceClosedMessage":"Kanturu Refinery Tower entrance closed.","Event":{"$ref":"42"}}""";
        gameConfig.PlugInConfigurations.Add(kanturuConfig);

        var announcementsConfig = context.CreateNew<PlugInConfiguration>();
        announcementsConfig.TypeId = typeof(ServerAnnouncementsPlugIn).GUID;
        announcementsConfig.CustomConfiguration = """{"$id":"1","Messages":{"$id":"2","$values":[{"$id":"3","Text":"Our team will never ask you for your password."},{"$id":"4","Text":"Đội ngũ quản trị sẽ không bao giờ hỏi mật khẩu của bạn."},{"$id":"5","Text":"Host custom rule"}]}}""";
        gameConfig.PlugInConfigurations.Add(announcementsConfig);

        var goldenConfig = context.CreateNew<PlugInConfiguration>();
        goldenConfig.TypeId = typeof(GoldenInvasionPlugIn).GUID;
        goldenConfig.CustomConfiguration = """{"StartMessage":"[{mapName}] Golden invasion!","EndMessage":"[{mapName}] Golden invasion has ended.||vi=[{mapName}] Đợt Rồng Vàng / Quái Vàng xâm lăng đã kết thúc."}""";
        gameConfig.PlugInConfigurations.Add(goldenConfig);

        await context.SaveChangesAsync().ConfigureAwait(false);

        var s6Update = new LocalizeEventNoticesUpdatePlugInSeason6();
        await s6Update.ApplyUpdateAsync(context, gameConfig).ConfigureAwait(false);

        var chaosParsed = JsonNode.Parse(chaosConfig.CustomConfiguration!)!.AsObject();
        var chaosOpen = chaosParsed["EntranceOpenedMessage"]!.GetValue<string>();
        Assert.That(chaosOpen, Does.Contain("||vi=Cổng Hỗn Nguyên Lâu đang mở và sẽ đóng sau {0} phút."));
        Assert.That(chaosParsed["EntranceClosedMessage"]!.GetValue<string>(), Is.EqualTo("Custom closed message"));

        var kanturuParsed = JsonNode.Parse(kanturuConfig.CustomConfiguration!)!.AsObject();
        Assert.That(kanturuParsed["Event"]!["$ref"]!.GetValue<string>(), Is.EqualTo("42"));
        Assert.That(kanturuParsed["EntranceOpenedMessage"]!.GetValue<string>(), Does.Contain("||vi=Cổng Tháp Tinh Luyện Kanturu"));
        Assert.That(kanturuParsed["EntranceClosedMessage"]!.GetValue<string>(), Does.Contain("||vi=Cổng Tháp Tinh Luyện Kanturu đã đóng."));

        var annParsed = JsonNode.Parse(announcementsConfig.CustomConfiguration!)!.AsObject();
        var values = annParsed["Messages"]!["$values"]!.AsArray();
        Assert.That(values[0]!["Text"]!.GetValue<string>(), Does.Contain("Our team will never ask you for your password.||vi="));
        Assert.That(values[1]!["Text"]!.GetValue<string>(), Does.Contain("Our team will never ask you for your password.||vi=Đội ngũ quản trị"));
        Assert.That(values[2]!["Text"]!.GetValue<string>(), Is.EqualTo("Host custom rule"));

        // Re-running is idempotent.
        var snapshot = kanturuConfig.CustomConfiguration;
        await s6Update.ApplyUpdateAsync(context, gameConfig).ConfigureAwait(false);
        Assert.That(kanturuConfig.CustomConfiguration, Is.EqualTo(snapshot));

        // Verify Classic 0.97d update covers the same transformation.
        var classicHappy = context.CreateNew<PlugInConfiguration>();
        classicHappy.TypeId = typeof(HappyHourPlugIn).GUID;
        classicHappy.CustomConfiguration = """{"StartMessage":{"Value":"Happy Hour event has been started!"},"EndMessage":"Happy Hour event has ended!"}""";
        gameConfig.PlugInConfigurations.Add(classicHappy);

        var classicUpdate = new LocalizeEventNoticesUpdatePlugIn097d();
        await classicUpdate.ApplyUpdateAsync(context, gameConfig).ConfigureAwait(false);
        var happyParsed = JsonNode.Parse(classicHappy.CustomConfiguration!)!.AsObject();
        Assert.That(happyParsed["StartMessage"]!["Value"]!.GetValue<string>(), Does.Contain("||vi=Sự kiện giờ vàng đã bắt đầu!"));
        Assert.That(happyParsed["EndMessage"]!.GetValue<string>(), Does.Contain("||vi=Sự kiện giờ vàng đã kết thúc!"));

        var goldenParsed = JsonNode.Parse(goldenConfig.CustomConfiguration!)!.AsObject();
        Assert.That(goldenParsed["StartMessage"]!.GetValue<string>(), Is.EqualTo("[{mapName}] Golden invasion!||vi=[{mapName}] Quái vật vàng xâm lăng!"));
        Assert.That(goldenParsed["EndMessage"]!.GetValue<string>(), Is.EqualTo("[{mapName}] Golden invasion has ended.||vi=[{mapName}] Đợt quái vật vàng xâm lăng đã kết thúc."));
    }

    /// <summary>
    /// Verifies that default configurations translate both English and Vietnamese player cultures cleanly.
    /// </summary>
    [Test]
    public void DefaultConfigsResolveEnglishAndVietnameseByPlayerCulture()
    {
        var en = CultureInfo.GetCultureInfo("en");
        var vi = CultureInfo.GetCultureInfo("vi");

        var chaos = ChaosCastleStartConfiguration.Default;
        Assert.That(chaos.EntranceOpenedMessage.GetTranslation(en), Is.EqualTo("Chaos Castle entrance is open and closes in {0} minute(s)."));
        Assert.That(chaos.EntranceOpenedMessage.GetTranslation(vi), Is.EqualTo("Cổng Hỗn Nguyên Lâu đang mở và sẽ đóng sau {0} phút."));

        var happy = HappyHourConfiguration.Default;
        Assert.That(happy.StartMessage.GetTranslation(en), Is.EqualTo("Happy Hour event has been started!"));
        Assert.That(happy.StartMessage.GetTranslation(vi), Is.EqualTo("Sự kiện giờ vàng đã bắt đầu!"));

        var gm = new FindTheGmConfiguration();
        Assert.That(gm.StartMessage.GetTranslation(vi), Does.Contain("Truy tìm GM đã bắt đầu!"));
        Assert.That(gm.StartMessage.GetTranslation(en), Does.Contain("Find the GM has started!"));

        var golden = InvasionConfigurationDefaults.Golden;
        Assert.That(golden.StartMessage.GetTranslation(en), Is.EqualTo("[{mapName}] Golden invasion!"));
        Assert.That(golden.StartMessage.GetTranslation(vi), Is.EqualTo("[{mapName}] Quái vật vàng xâm lăng!"));
        Assert.That(golden.EndMessage.GetTranslation(en), Is.EqualTo("[{mapName}] Golden invasion has ended."));
        Assert.That(golden.EndMessage.GetTranslation(vi), Is.EqualTo("[{mapName}] Đợt quái vật vàng xâm lăng đã kết thúc."));

        var clearInv = new ClearInventoryChatCommandPlugIn.ClearInventoryConfiguration();
        Assert.That(clearInv.InventoryClearedMessage.GetTranslation(vi), Is.EqualTo("Đã xóa sạch hành trang"));
        Assert.That(clearInv.InventoryClearedMessage.GetTranslation(en), Is.EqualTo("Inventory cleared"));
    }
}
