using NUnit.Framework;
using System.Net;
using System.Text;
using System.Text.Json;

namespace HNMO.Launcher.Tests;

/// <summary>The host account command (start-hnmo.sh --create-admin / --reset-admin-password) and its secret file.</summary>
[TestFixture]
[NonParallelizable]
public sealed class HostAccountCliTests
{
    private string _save = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._save = Path.Combine(Path.GetTempPath(), "hnmo-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._save);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", null);
        Directory.Delete(this._save, recursive: true);
    }

    [Test]
    public void ParsesTheCommands()
    {
        var create = HostAccountCliArguments.Parse(["--create-admin", "--email", "me@example.com"]);
        Assert.That(create, Is.EqualTo(new HostAccountCliArguments(true, false, "admin", "me@example.com", null)));
        var reset = HostAccountCliArguments.Parse(["--reset-admin-password", "--name", "henry"]);
        Assert.That(reset, Is.EqualTo(new HostAccountCliArguments(false, true, "henry", null, null)));
        Assert.That(HostAccountCliArguments.Parse(["--foreground"]), Is.Null);
        Assert.That(HostAccountCliArguments.Parse(["--create-admin", "--reset-admin-password"]), Is.Null);
        Assert.That(HostAccountCliArguments.IsHostAccountCommand(["--create-admin"]), Is.True);
        Assert.That(HostAccountCliArguments.IsHostAccountCommand(["--pack", "a", "b"]), Is.False);
    }

    [Test]
    public void ReadsTheWebPortFromTheSettings()
    {
        var file = Path.Combine(this._save, "hnmo-settings.json");
        Assert.That(HostAccountCli.ReadWebPort(file), Is.EqualTo(8080));
        File.WriteAllText(file, "{ \"WebPort\": 9191 }");
        Assert.That(HostAccountCli.ReadWebPort(file), Is.EqualTo(9191));
        File.WriteAllText(file, "not json");
        Assert.That(HostAccountCli.ReadWebPort(file), Is.EqualTo(8080));
    }

    [Test]
    public void TheSecretFileHoldsTheSecretAndOnlyItMatches()
    {
        var token = HostSetupSecret.Create(this._save);

        Assert.That(token, Has.Length.EqualTo(64));
        Assert.That(File.ReadAllText(Path.Combine(this._save, HostSetupSecret.FileName)), Is.EqualTo(token));
        Assert.That(HostSetupSecret.Matches(token, token), Is.True);
        Assert.That(HostSetupSecret.Matches("other", token), Is.False);
        Assert.That(HostSetupSecret.Matches(string.Empty, token), Is.False);
        Assert.That(HostSetupSecret.Matches(token, string.Empty), Is.False);
        if (!OperatingSystem.IsWindows())
        {
            Assert.That(File.GetUnixFileMode(Path.Combine(this._save, HostSetupSecret.FileName)), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        }
    }

    [Test]
    public async Task CreatesTheFirstAccountWithoutPrintingThePassword()
    {
        using var server = new FakeLauncher(needsFirstAccount: true, postStatus: "Done");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), $"{{ \"WebPort\": {server.Port} }}");
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", "a long enough host password");
        var output = new StringWriter();

        var code = await HostAccountCli.RunAsync(["--create-admin", "--accept-disclaimer", "--email", "me@example.com", "--save", this._save], TextReader.Null, output);

        Assert.That(code, Is.Zero);
        Assert.That(output.ToString(), Does.Contain("was created").And.Not.Contain("a long enough host password"));
        using var body = JsonDocument.Parse(server.LastBody!);
        Assert.That(body.RootElement.GetProperty("name").GetString(), Is.EqualTo("admin"));
        Assert.That(body.RootElement.GetProperty("email").GetString(), Is.EqualTo("me@example.com"));
        Assert.That(body.RootElement.GetProperty("confirmation").GetString(), Is.EqualTo("a long enough host password"));
        Assert.That(body.RootElement.GetProperty("disclaimerAccepted").GetBoolean(), Is.True);
        Assert.That(server.LastPath, Is.EqualTo("/api/control/host-account"));
    }

    [Test]
    public async Task CreateRefusesWithoutDisclaimerAcceptance()
    {
        using var server = new FakeLauncher(needsFirstAccount: true, postStatus: "Done");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), $"{{ \"WebPort\": {server.Port} }}");
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", "a long enough host password");
        var output = new StringWriter();

        var code = await HostAccountCli.RunAsync(["--create-admin", "--email", "me@example.com", "--save", this._save], TextReader.Null, output);

        Assert.That(code, Is.EqualTo(2));
        Assert.That(output.ToString(), Does.Contain("disclaimer"));
        Assert.That(server.LastBody, Is.Null);
    }

    [Test]
    public async Task CreateSendsTheSecretFromTheSaveFolderWhenPresent()
    {
        using var server = new FakeLauncher(needsFirstAccount: true, postStatus: "Done");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), $"{{ \"WebPort\": {server.Port} }}");
        var token = HostSetupSecret.Create(this._save);
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", "a long enough host password");
        var output = new StringWriter();

        var code = await HostAccountCli.RunAsync(["--create-admin", "--accept-disclaimer", "--email", "me@example.com", "--save", this._save], TextReader.Null, output);

        Assert.That(code, Is.Zero);
        Assert.That(server.LastPath, Is.EqualTo("/api/control/host-account"));
        Assert.That(server.LastToken, Is.EqualTo(token));
    }

    [Test]
    public async Task RefusesToCreateWhenAnAccountExists()
    {
        using var server = new FakeLauncher(needsFirstAccount: false, postStatus: "Done");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), $"{{ \"WebPort\": {server.Port} }}");
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", "a long enough host password");
        var output = new StringWriter();

        var code = await HostAccountCli.RunAsync(["--create-admin", "--email", "me@example.com", "--save", this._save], TextReader.Null, output);

        Assert.That(code, Is.EqualTo(1));
        Assert.That(output.ToString(), Does.Contain("exists already"));
        Assert.That(server.LastBody, Is.Null, "Nothing is sent.");
    }

    [Test]
    public async Task CreateNeedsAnEmail()
    {
        var output = new StringWriter();

        var code = await HostAccountCli.RunAsync(["--create-admin", "--save", this._save], TextReader.Null, output);

        Assert.That(code, Is.EqualTo(2));
        Assert.That(output.ToString(), Does.Contain("--email"));
    }

    [Test]
    public async Task ResetSendsTheSecretFromTheSaveFolder()
    {
        using var server = new FakeLauncher(needsFirstAccount: false, postStatus: "Done");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), $"{{ \"WebPort\": {server.Port} }}");
        var token = HostSetupSecret.Create(this._save);
        var typed = new Queue<string?>(["new long password 1234", "new long password 1234"]);
        var output = new StringWriter();

        var code = await HostAccountCli.RunAsync(["--reset-admin-password", "--save", this._save], TextReader.Null, output, () => typed.Dequeue());

        Assert.That(code, Is.Zero);
        Assert.That(server.LastPath, Is.EqualTo("/api/control/host-account/reset"));
        Assert.That(server.LastToken, Is.EqualTo(token));
        Assert.That(output.ToString(), Does.Not.Contain("new long password 1234"));
    }

    [Test]
    public async Task ResetWithoutTheSecretFileSaysWhere()
    {
        using var server = new FakeLauncher(needsFirstAccount: false, postStatus: "Done");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), $"{{ \"WebPort\": {server.Port} }}");
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", "a long enough host password");
        var output = new StringWriter();

        var code = await HostAccountCli.RunAsync(["--reset-admin-password", "--save", this._save], TextReader.Null, output);

        Assert.That(code, Is.EqualTo(1));
        Assert.That(output.ToString(), Does.Contain(HostSetupSecret.FileName));
        Assert.That(server.LastBody, Is.Null);
    }

    /// <summary>Stands in for the running launcher's host-account endpoints.</summary>
    private sealed class FakeLauncher : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly bool _needsFirstAccount;
        private readonly string _postStatus;

        public FakeLauncher(bool needsFirstAccount, string postStatus)
        {
            this._needsFirstAccount = needsFirstAccount;
            this._postStatus = postStatus;
            for (var attempt = 0; ; attempt++)
            {
                this.Port = Random.Shared.Next(20000, 60000);
                this._listener.Prefixes.Clear();
                this._listener.Prefixes.Add($"http://127.0.0.1:{this.Port}/");
                try
                {
                    this._listener.Start();
                    break;
                }
                catch (HttpListenerException) when (attempt < 20)
                {
                }
            }

            _ = Task.Run(this.LoopAsync);
        }

        public int Port { get; }

        public string? LastBody { get; private set; }

        public string? LastPath { get; private set; }

        public string? LastToken { get; private set; }

        public void Dispose() => this._listener.Close();

        private async Task LoopAsync()
        {
            while (this._listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await this._listener.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                string reply;
                if (context.Request.HttpMethod == "GET")
                {
                    reply = JsonSerializer.Serialize(new { adminReachable = true, databaseReady = true, needsFirstAccount = this._needsFirstAccount });
                }
                else
                {
                    using var reader = new StreamReader(context.Request.InputStream);
                    this.LastBody = await reader.ReadToEndAsync();
                    this.LastPath = context.Request.Url!.AbsolutePath;
                    this.LastToken = context.Request.Headers[HostSetupSecret.HeaderName];
                    reply = JsonSerializer.Serialize(new { status = this._postStatus });
                }

                var bytes = Encoding.UTF8.GetBytes(reply);
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(bytes);
                context.Response.Close();
            }
        }
    }
}
