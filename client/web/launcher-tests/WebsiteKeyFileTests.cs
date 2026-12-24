using NUnit.Framework;
using System.Text.Json;

namespace HNMO.Launcher.Tests;

/// <summary>The website key made with the host account: written once to save/api-key.txt, never overwritten.</summary>
[TestFixture]
[NonParallelizable]
public sealed class WebsiteKeyFileTests
{
    private const string Key = "omu_testkeytestkeytestkeytestkeytestkeytestkey";
    private string _save = string.Empty;

    private string KeyPath => Path.Combine(this._save, "api-key.txt");

    [SetUp]
    public void SetUp()
    {
        this._save = Path.Combine(Path.GetTempPath(), "hnmo-key-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._save);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(this._save, recursive: true);

    [Test]
    public void WritesTheKeyWhenTheFileIsMissing()
    {
        Assert.That(WebsiteKeyFile.SaveIfMissing(this.KeyPath, Key), Is.EqualTo(WebsiteKeyFile.Outcome.Created));
        Assert.That(File.ReadAllText(this.KeyPath), Is.EqualTo(Key));
        if (!OperatingSystem.IsWindows())
        {
            Assert.That(File.GetUnixFileMode(this.KeyPath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        }
    }

    [Test]
    public void CreatesTheFolderToo()
    {
        var path = Path.Combine(this._save, "deeper", "api-key.txt");
        Assert.That(WebsiteKeyFile.SaveIfMissing(path, Key), Is.EqualTo(WebsiteKeyFile.Outcome.Created));
        Assert.That(File.ReadAllText(path), Is.EqualTo(Key));
    }

    [Test]
    public void NeverOverwritesAnExistingKey()
    {
        File.WriteAllText(this.KeyPath, "omu_the_hosts_own_key\n");

        Assert.That(WebsiteKeyFile.SaveIfMissing(this.KeyPath, Key), Is.EqualTo(WebsiteKeyFile.Outcome.Kept));
        Assert.That(File.ReadAllText(this.KeyPath), Is.EqualTo("omu_the_hosts_own_key\n"));
    }

    [TestCase("")]
    [TestCase("  \r\n")]
    public void ReplacesAnEmptyFile(string content)
    {
        File.WriteAllText(this.KeyPath, content);

        Assert.That(WebsiteKeyFile.SaveIfMissing(this.KeyPath, Key), Is.EqualTo(WebsiteKeyFile.Outcome.Created));
        Assert.That(File.ReadAllText(this.KeyPath), Is.EqualTo(Key));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void NoKeyWritesNothing(string? key)
    {
        Assert.That(WebsiteKeyFile.SaveIfMissing(this.KeyPath, key), Is.EqualTo(WebsiteKeyFile.Outcome.Failed));
        Assert.That(File.Exists(this.KeyPath), Is.False);
    }

    [Test]
    public void AFileWhichCannotBeWrittenIsAFailureNotAnException()
    {
        // The path is a folder: it can't be read or written as a file.
        Directory.CreateDirectory(this.KeyPath);

        Assert.That(() => WebsiteKeyFile.SaveIfMissing(this.KeyPath, Key), Throws.Nothing);
        Assert.That(WebsiteKeyFile.SaveIfMissing(this.KeyPath, Key), Is.EqualTo(WebsiteKeyFile.Outcome.Failed));
    }

    [Test]
    public void TheAnswerKeepsTheAccountAndNeverCarriesTheKeyOn()
    {
        var answer = JsonSerializer.Serialize(new { status = "Done", websiteKey = Key });

        var (body, outcome) = WebsiteKeyFile.Handle(this.KeyPath, answer, 200);

        Assert.That(outcome, Is.EqualTo(WebsiteKeyFile.Outcome.Created));
        Assert.That(body, Does.Not.Contain(Key).And.Contain("\"status\":\"Done\"").And.Contain("\"websiteConnection\":\"created\""));
        Assert.That(File.ReadAllText(this.KeyPath), Is.EqualTo(Key));
    }

    [Test]
    public void TheOneTimeSignInTokenGoesOnToTheControlPageButNeverTheKey()
    {
        const string Token = "Ab3-_xYzAb3-_xYzAb3-_xYzAb3-_xYzAb3-_xYzAb3";
        var answer = JsonSerializer.Serialize(new { status = "Done", websiteKey = Key, signInToken = Token });

        var (body, outcome) = WebsiteKeyFile.Handle(this.KeyPath, answer, 200);

        Assert.That(outcome, Is.EqualTo(WebsiteKeyFile.Outcome.Created));
        using var document = JsonDocument.Parse(body);
        Assert.That(document.RootElement.GetProperty("signInToken").GetString(), Is.EqualTo(Token));
        Assert.That(document.RootElement.GetProperty("status").GetString(), Is.EqualTo("Done"));
        Assert.That(document.RootElement.TryGetProperty("websiteKey", out _), Is.False);
        Assert.That(body, Does.Not.Contain(Key));
    }

    [Test]
    public void AnOddSignInTokenOrTheKeyItselfIsNotPassedOn()
    {
        foreach (var token in new object?[] { "has space", "<script>", new string('a', 129), "", 42, null, Key })
        {
            File.Delete(this.KeyPath);
            var answer = JsonSerializer.Serialize(new { status = "Done", websiteKey = Key, signInToken = token });

            var (body, _) = WebsiteKeyFile.Handle(this.KeyPath, answer, 200);

            using var document = JsonDocument.Parse(body);
            Assert.That(document.RootElement.TryGetProperty("signInToken", out _), Is.False, $"token {token}");
            Assert.That(body, Does.Not.Contain(Key));
        }
    }

    [Test]
    public void AFailedWriteStillAnswersDone()
    {
        Directory.CreateDirectory(this.KeyPath);
        var answer = JsonSerializer.Serialize(new { status = "Done", websiteKey = Key });

        var (body, outcome) = WebsiteKeyFile.Handle(this.KeyPath, answer, 200);

        Assert.That(outcome, Is.EqualTo(WebsiteKeyFile.Outcome.Failed));
        Assert.That(body, Does.Not.Contain(Key).And.Contain("\"status\":\"Done\"").And.Contain("\"websiteConnection\":\"failed\""));
    }

    [Test]
    public void ADoneAnswerWithoutAKeyIsMarkedFailedAndOtherAnswersPassUntouched()
    {
        var noKey = WebsiteKeyFile.Handle(this.KeyPath, "{\"status\":\"Done\"}", 200);
        Assert.That(noKey.Outcome, Is.EqualTo(WebsiteKeyFile.Outcome.Failed));
        Assert.That(noKey.Body, Does.Contain("\"websiteConnection\":\"failed\""));

        foreach (var (text, code) in new[] { ("{\"status\":\"NotAllowed\"}", 409), ("{\"status\":\"WeakPassword\"}", 400), ("not json", 200), ("[1]", 200) })
        {
            var passed = WebsiteKeyFile.Handle(this.KeyPath, text, code);
            Assert.That(passed, Is.EqualTo((text, (WebsiteKeyFile.Outcome?)null)));
        }

        Assert.That(File.Exists(this.KeyPath), Is.False);
    }

    [Test]
    public void TheCommandTellsWhatHappenedToTheWebsiteConnection()
    {
        var parsed = new HostAccountCliArguments(true, false, "admin", "me@example.com", null);

        Assert.That(HostAccountCli.Describe("Done", parsed, System.Net.HttpStatusCode.OK, "created"), Does.Contain("website connection was made"));
        Assert.That(HostAccountCli.Describe("Done", parsed, System.Net.HttpStatusCode.OK, "kept"), Does.Contain("was kept"));
        Assert.That(HostAccountCli.Describe("Done", parsed, System.Net.HttpStatusCode.OK, "failed"), Does.Contain("open the admin panel and use API keys").And.Not.Contain("127.0.0.1").And.Not.Contain("save/api-key.txt"));
    }
}
