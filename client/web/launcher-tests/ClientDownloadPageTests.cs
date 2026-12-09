using System.Text.Json;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class ClientDownloadPageTests
{
    [Test]
    public void BuildServerProfileJsonProducesValidHostProfileSchema()
    {
        var json = ClientDownloadPage.BuildServerProfileJson("  My\nHNMO Server  ", "[play.example.com]", 44406);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.That(root.GetProperty("schemaVersion").GetInt32(), Is.EqualTo(1));
        Assert.That(root.GetProperty("displayName").GetString(), Is.EqualTo("MyHNMO Server"));
        Assert.That(root.GetProperty("host").GetString(), Is.EqualTo("play.example.com"));
        Assert.That(root.GetProperty("port").GetInt32(), Is.EqualTo(44406));
    }

    [Test]
    public void RenderHtmlEncodesServerFieldsAndLinksBothDownloads()
    {
        var html = ClientDownloadPage.RenderHtml("HNMO <Test>", "play.example.com", 47406, "https://download.hnmo.au/releases/1.0.6/HNMO-client.zip");

        Assert.That(html, Does.Contain("HNMO &lt;Test&gt;"));
        Assert.That(html, Does.Contain("play.example.com:47406"));
        Assert.That(html, Does.Contain("https://download.hnmo.au/releases/1.0.6/HNMO-client.zip"));
        Assert.That(html, Does.Contain("/download/hnmo-server.json"));
    }
}
