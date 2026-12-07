// <copyright file="HostProfileTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;

/// <summary>
/// Tests for <see cref="HostProfileLoader"/>: parsing, validation and lookup next to the launcher.
/// </summary>
[TestFixture]
internal class HostProfileTest
{
    private const string SampleJson = """{"schemaVersion":1,"displayName":"MU Host A","host":"play.host-a.vn","port":44406}""";

    private string _directory = null!;

    /// <summary>
    /// Creates an empty folder for each test.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._directory = Path.Combine(Path.GetTempPath(), "hnmo-launcher-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._directory);
    }

    /// <summary>
    /// Removes the folder.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        Directory.Delete(this._directory, recursive: true);
    }

    /// <summary>
    /// The owner's sample profile is valid.
    /// </summary>
    [Test]
    public void SampleIsValid()
    {
        var result = HostProfileLoader.Parse(SampleJson, "x");
        Assert.That(result.Status, Is.EqualTo(HostProfileStatus.Valid), result.Error);
        Assert.That(result.Profile, Is.EqualTo(new HostProfile("MU Host A", "play.host-a.vn", 44406)));
        Assert.That(result.Profile!.Endpoint, Is.EqualTo("play.host-a.vn:44406"));
    }

    /// <summary>
    /// Valid hosts: DNS names and IP literals.
    /// </summary>
    /// <param name="host">The host.</param>
    [TestCase("play.host-a.vn")]
    [TestCase("localhost")]
    [TestCase("a-b.c1.example.com.")]
    [TestCase("192.168.1.20")]
    [TestCase("127.127.127.127")]
    [TestCase("2001:db8::1")]
    [TestCase("xn--mu-vit-nam.vn")]
    public void ValidHost(string host)
    {
        Assert.That(HostProfileLoader.ValidateHost(host), Is.Null);
    }

    /// <summary>
    /// Invalid hosts: schemes, paths, ports, spaces, bad IPs and bad labels.
    /// </summary>
    /// <param name="host">The host.</param>
    [TestCase("")]
    [TestCase("http://play.host-a.vn")]
    [TestCase("play.host-a.vn/login")]
    [TestCase("play.host-a.vn:44406")]
    [TestCase("play host.vn")]
    [TestCase(" play.host-a.vn")]
    [TestCase("256.1.1.1")]
    [TestCase("1.2.3")]
    [TestCase("1")]
    [TestCase("-bad.example.com")]
    [TestCase("bad-.example.com")]
    [TestCase("bad..example.com")]
    [TestCase("under_score.example.com")]
    [TestCase("bad\\path")]
    [TestCase("ünicode.vn")]
    public void InvalidHost(string host)
    {
        Assert.That(HostProfileLoader.ValidateHost(host), Is.Not.Null);
    }

    /// <summary>
    /// Host names longer than DNS allows are rejected.
    /// </summary>
    [Test]
    public void TooLongHostNameIsInvalid()
    {
        Assert.That(HostProfileLoader.ValidateHost(new string('a', 64) + ".vn"), Is.Not.Null);
        Assert.That(HostProfileLoader.ValidateHost(string.Join('.', Enumerable.Repeat(new string('a', 63), 4))), Is.Not.Null);
    }

    /// <summary>
    /// Invalid profiles give an error naming the problem and no profile.
    /// </summary>
    /// <param name="json">The content.</param>
    /// <param name="expectedErrorPart">A part of the expected error.</param>
    [TestCase("", "not valid JSON")]
    [TestCase("{", "not valid JSON")]
    [TestCase("[]", "JSON object")]
    [TestCase("""{"displayName":"A","host":"a.vn","port":1}""", "schemaVersion")]
    [TestCase("""{"schemaVersion":2,"displayName":"A","host":"a.vn","port":1}""", "schemaVersion")]
    [TestCase("""{"schemaVersion":"1","displayName":"A","host":"a.vn","port":1}""", "schemaVersion")]
    [TestCase("""{"schemaVersion":1,"host":"a.vn","port":1}""", "displayName")]
    [TestCase("""{"schemaVersion":1,"displayName":"   ","host":"a.vn","port":1}""", "displayName")]
    [TestCase("""{"schemaVersion":1,"displayName":"A\u0007","host":"a.vn","port":1}""", "displayName")]
    [TestCase("""{"schemaVersion":1,"displayName":"A","port":1}""", "host")]
    [TestCase("""{"schemaVersion":1,"displayName":"A","host":"https://a.vn/","port":1}""", "host")]
    [TestCase("""{"schemaVersion":1,"displayName":"A","host":"a.vn"}""", "port")]
    [TestCase("""{"schemaVersion":1,"displayName":"A","host":"a.vn","port":0}""", "port")]
    [TestCase("""{"schemaVersion":1,"displayName":"A","host":"a.vn","port":65536}""", "port")]
    [TestCase("""{"schemaVersion":1,"displayName":"A","host":"a.vn","port":44406.5}""", "port")]
    [TestCase("""{"schemaVersion":1,"displayName":"A","host":"a.vn","port":"44406"}""", "port")]
    public void InvalidProfile(string json, string expectedErrorPart)
    {
        var result = HostProfileLoader.Parse(json, "x");
        Assert.That(result.Status, Is.EqualTo(HostProfileStatus.Invalid));
        Assert.That(result.Profile, Is.Null);
        Assert.That(result.Error, Does.Contain(expectedErrorPart));
    }

    /// <summary>
    /// A display name longer than the limit is rejected; one at the limit is accepted.
    /// </summary>
    [Test]
    public void DisplayNameLength()
    {
        string Json(int length) => $$"""{"schemaVersion":1,"displayName":"{{new string('n', length)}}","host":"a.vn","port":1}""";
        Assert.That(HostProfileLoader.Parse(Json(HostProfile.MaxDisplayNameLength), "x").Status, Is.EqualTo(HostProfileStatus.Valid));
        Assert.That(HostProfileLoader.Parse(Json(HostProfile.MaxDisplayNameLength + 1), "x").Status, Is.EqualTo(HostProfileStatus.Invalid));
    }

    /// <summary>
    /// Port bounds 1 and 65535 are valid; the display name is trimmed; unknown fields and comments are tolerated.
    /// </summary>
    [Test]
    public void BoundsTrimAndTolerance()
    {
        var low = HostProfileLoader.Parse("""{"schemaVersion":1,"displayName":" A ","host":"1.2.3.4","port":1}""", "x");
        var high = HostProfileLoader.Parse(
            """
            // bundled by the host
            {"schemaVersion":1,"displayName":"B","host":"b.vn","port":65535,"note":"extra",}
            """,
            "x");
        Assert.That(low.Profile, Is.EqualTo(new HostProfile("A", "1.2.3.4", 1)));
        Assert.That(high.Profile, Is.EqualTo(new HostProfile("B", "b.vn", 65535)));
    }

    /// <summary>
    /// No file in the folder means <see cref="HostProfileStatus.Missing"/>, so the old server list stays.
    /// </summary>
    [Test]
    public void MissingFile()
    {
        var result = HostProfileLoader.Load(this._directory);
        Assert.That(result.Status, Is.EqualTo(HostProfileStatus.Missing));
        Assert.That(result.FilePath, Is.EqualTo(Path.Combine(this._directory, HostProfile.FileName)));
    }

    /// <summary>
    /// The file is read from the given folder, whatever the working directory is, also with a UTF-8 BOM.
    /// </summary>
    [Test]
    public void LoadsFromFolderNotWorkingDirectory()
    {
        File.WriteAllText(Path.Combine(this._directory, HostProfile.FileName), SampleJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var previous = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = Path.GetTempPath();
            var result = HostProfileLoader.Load(this._directory);
            Assert.That(result.Status, Is.EqualTo(HostProfileStatus.Valid), result.Error);
            Assert.That(result.Profile!.Host, Is.EqualTo("play.host-a.vn"));
        }
        finally
        {
            Environment.CurrentDirectory = previous;
        }
    }

    /// <summary>
    /// An invalid file in the folder is reported as invalid, with the path.
    /// </summary>
    [Test]
    public void InvalidFile()
    {
        var path = Path.Combine(this._directory, HostProfile.FileName);
        File.WriteAllText(path, """{"schemaVersion":1,"displayName":"A","host":"a.vn","port":99999}""");
        var result = HostProfileLoader.Load(this._directory);
        Assert.That(result.Status, Is.EqualTo(HostProfileStatus.Invalid));
        Assert.That(result.FilePath, Is.EqualTo(path));
    }

    /// <summary>
    /// The launcher's folder is the folder of the running assembly, not the working directory.
    /// </summary>
    [Test]
    public void LauncherDirectoryIsBaseDirectory()
    {
        Assert.That(HostProfileLoader.LauncherDirectory, Is.EqualTo(AppContext.BaseDirectory));
        Assert.That(
            Path.GetFullPath(HostProfileLoader.LauncherDirectory),
            Is.EqualTo(Path.GetFullPath(Path.GetDirectoryName(typeof(HostProfileLoader).Assembly.Location)! + Path.DirectorySeparatorChar)));
    }
}
