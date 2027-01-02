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
    private string? _previousAdminPassword;

    [SetUp]
    public void SetUp()
    {
        this._previousAdminPassword = Environment.GetEnvironmentVariable("HNMO_ADMIN_PASSWORD");
        this._save = Path.Combine(Path.GetTempPath(), "hnmo-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._save);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", this._previousAdminPassword);
        if (!string.IsNullOrEmpty(this._save) && Directory.Exists(this._save))
        {
            Directory.Delete(this._save, recursive: true);
        }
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
        File.WriteAllText(file, "{ \"WebPort\": 8080, \"WebUrls\": \"http://0.0.0.0:18082;http://127.0.0.1:18083\" }");
        Assert.That(HostAccountCli.ReadWebPort(file), Is.EqualTo(18082));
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

        var code = await HostAccountCli.RunAsync(["--create-admin", "--accept-disclaimer", "--server-name", "My  Server", "--email", "me@example.com", "--save", this._save], TextReader.Null, output);

        Assert.That(code, Is.Zero);
        Assert.That(output.ToString(), Does.Contain("was created").And.Not.Contain("a long enough host password"));
        using var body = JsonDocument.Parse(server.LastBody!);
        Assert.That(body.RootElement.GetProperty("name").GetString(), Is.EqualTo("admin"));
        Assert.That(body.RootElement.GetProperty("email").GetString(), Is.EqualTo("me@example.com"));
        Assert.That(body.RootElement.GetProperty("serverName").GetString(), Is.EqualTo("My Server"));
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

    /// <summary>The whole agreement is printed before the question, also with --accept-disclaimer, and its version and language are sent.</summary>
    [TestCase("en", true)]
    [TestCase("vi", true)]
    [TestCase("vi", false)]
    public async Task CreatePrintsTheWholeAgreementAndSendsWhatWasShown(string language, bool acceptedByOption)
    {
        using var server = new FakeLauncher(needsFirstAccount: true, postStatus: "Done");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), $"{{ \"WebPort\": {server.Port} }}");
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", "a long enough host password");
        var output = new StringWriter();
        string[] args = ["--create-admin", "--language", language, "--email", "me@example.com", "--save", this._save];

        var code = await HostAccountCli.RunAsync(acceptedByOption ? [.. args, "--accept-disclaimer"] : args, new StringReader(acceptedByOption ? "Typed Server\n" : "y\nTyped Server\n"), output);

        Assert.That(code, Is.Zero);
        var agreement = HNMO.Interfaces.HostAgreement.Text(language);
        var printed = output.ToString().ReplaceLineEndings("\n");
        Assert.That(printed, Does.Contain(string.Join('\n', [agreement.Heading, .. agreement.Points, agreement.AcceptSentence])));
        Assert.That(printed.Contains("[y/N]", StringComparison.Ordinal), Is.EqualTo(!acceptedByOption));
        using var body = JsonDocument.Parse(server.LastBody!);
        Assert.That(body.RootElement.GetProperty("disclaimerVersion").GetString(), Is.EqualTo(HNMO.Interfaces.HostAgreement.Version));
        Assert.That(body.RootElement.GetProperty("language").GetString(), Is.EqualTo(language));
        Assert.That(body.RootElement.GetProperty("serverName").GetString(), Is.EqualTo("Typed Server"));
    }

    /// <summary>The server takes no account without a name of its own, so the command says it before anything is sent.</summary>
    [TestCase("--server-name", "HNMO")]
    [TestCase("--server-name", "ab")]
    [TestCase("--accept-disclaimer", "")]
    public async Task ANameOfTheServerIsNeeded(string option, string value)
    {
        using var server = new FakeLauncher(needsFirstAccount: true, postStatus: "Done");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), $"{{ \"WebPort\": {server.Port} }}");
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", "a long enough host password");
        var output = new StringWriter();
        var code = await HostAccountCli.RunAsync(["--create-admin", "--accept-disclaimer", "--email", "me@example.com", "--save", this._save, option, value], TextReader.Null, output);
        Assert.That(code, Is.EqualTo(2));
        Assert.That(output.ToString(), Does.Contain("--server-name"));
        Assert.That(server.LastBody, Is.Null);
    }

    [Test]
    public async Task AnUnknownLanguageIsRefused()
    {
        var output = new StringWriter();
        Assert.That(await HostAccountCli.RunAsync(["--create-admin", "--language", "de", "--email", "me@example.com", "--save", this._save], TextReader.Null, output), Is.EqualTo(2));
        Assert.That(output.ToString(), Does.Contain("--language"));
    }

    [Test]
    public async Task CreateSendsTheSecretFromTheSaveFolderWhenPresent()
    {
        using var server = new FakeLauncher(needsFirstAccount: true, postStatus: "Done");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), $"{{ \"WebPort\": {server.Port} }}");
        var token = HostSetupSecret.Create(this._save);
        Environment.SetEnvironmentVariable("HNMO_ADMIN_PASSWORD", "a long enough host password");
        var output = new StringWriter();

        var code = await HostAccountCli.RunAsync(["--create-admin", "--accept-disclaimer", "--server-name", "My  Server", "--email", "me@example.com", "--save", this._save], TextReader.Null, output);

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

    [Test]
    public async Task FakeLauncherDisposesCleanlyUnderRapidSetupAndHandlesUnknownRoutesSafelyAsync()
    {
        int boundPort;
        using (var server = new FakeLauncher(needsFirstAccount: true, postStatus: "Done"))
        {
            boundPort = server.Port;
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var missing = await http.GetAsync($"http://127.0.0.1:{boundPort}/nonexistent");
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(server.RequestCount, Is.EqualTo(1));
        }

        // Idempotent second disposal via a separate listener verifies clean socket release & loop exit.
        var second = new FakeLauncher(needsFirstAccount: false, postStatus: "Done");
        second.Dispose();
        second.Dispose();
    }

    /// <summary>Stands in for the running launcher's host-account endpoints.</summary>
    private sealed class FakeLauncher : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loopTask;
        private readonly bool _needsFirstAccount;
        private readonly string _postStatus;
        private string? _lastBody;
        private string? _lastPath;
        private string? _lastToken;
        private int _requestCount;
        private int _disposed;

        public FakeLauncher(bool needsFirstAccount, string postStatus)
        {
            this._needsFirstAccount = needsFirstAccount;
            this._postStatus = postStatus;

            HttpListener? boundListener = null;
            var boundPort = 0;
            for (var attempt = 0; attempt < 32; attempt++)
            {
                var candidatePort = AllocateEphemeralPort();
                var candidate = new HttpListener();
                candidate.Prefixes.Add($"http://127.0.0.1:{candidatePort}/");
                try
                {
                    candidate.Start();
                    boundListener = candidate;
                    boundPort = candidatePort;
                    break;
                }
                catch (HttpListenerException)
                {
                    candidate.Close();
                }
            }

            if (boundListener is null)
            {
                throw new InvalidOperationException("Unable to bind an ephemeral HttpListener port for FakeLauncher.");
            }

            this._listener = boundListener;
            this.Port = boundPort;
            this._loopTask = Task.Run(this.LoopAsync);
        }

        public int Port { get; }

        public string? LastBody => Volatile.Read(ref this._lastBody);

        public string? LastPath => Volatile.Read(ref this._lastPath);

        public string? LastToken => Volatile.Read(ref this._lastToken);

        public int RequestCount => Volatile.Read(ref this._requestCount);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) != 0)
            {
                return;
            }

            this._stop.Cancel();
            try
            {
                this._listener.Stop();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                this._listener.Close();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                this._loopTask.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException)
            {
            }

            this._stop.Dispose();
        }

        private static int AllocateEphemeralPort()
        {
            using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private async Task LoopAsync()
        {
            while (!this._stop.IsCancellationRequested && this._listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await this._listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                {
                    return;
                }

                try
                {
                    Interlocked.Increment(ref this._requestCount);
                    var path = context.Request.Url?.AbsolutePath ?? string.Empty;
                    string reply;
                    if (string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(path, "/api/control/host-account", StringComparison.Ordinal))
                    {
                        context.Response.StatusCode = (int)HttpStatusCode.OK;
                        reply = JsonSerializer.Serialize(new { adminReachable = true, databaseReady = true, needsFirstAccount = this._needsFirstAccount });
                    }
                    else if (string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)
                        && (string.Equals(path, "/api/control/host-account", StringComparison.Ordinal)
                            || string.Equals(path, "/api/control/host-account/reset", StringComparison.Ordinal)))
                    {
                        using var reader = new StreamReader(context.Request.InputStream);
                        Volatile.Write(ref this._lastBody, await reader.ReadToEndAsync(this._stop.Token).ConfigureAwait(false));
                        Volatile.Write(ref this._lastPath, path);
                        Volatile.Write(ref this._lastToken, context.Request.Headers[HostSetupSecret.HeaderName]);
                        context.Response.StatusCode = (int)HttpStatusCode.OK;
                        reply = JsonSerializer.Serialize(new { status = this._postStatus });
                    }
                    else
                    {
                        context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                        reply = """{"error":"not_found"}""";
                    }

                    var bytes = Encoding.UTF8.GetBytes(reply);
                    context.Response.ContentType = "application/json";
                    await context.Response.OutputStream.WriteAsync(bytes, this._stop.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException or OperationCanceledException)
                {
                    // Client disconnected or listener stopped during shutdown.
                }
                finally
                {
                    try
                    {
                        context.Response.Close();
                    }
                    catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                    {
                    }
                }
            }
        }
    }
}
