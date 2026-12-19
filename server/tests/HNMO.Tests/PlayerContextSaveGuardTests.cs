// <copyright file="PlayerContextSaveGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers;
using System.IO;
using System.IO.Pipelines;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Seasons;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.RemoteView;
using HNMO.Network;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nito.AsyncEx;
using Match = System.Text.RegularExpressions.Match;

/// <summary>
/// The player's own persistence context is never written once an asset commit of the player lost its answer
/// (<see cref="Player.DisconnectWithoutSave"/>). Two layers: the context itself refuses every save once it is blocked
/// (<see cref="ISaveBlockingContext"/>), whoever calls it; and a source scan which fails on a new save of a player's
/// context outside the reviewed methods.
/// </summary>
[TestFixture]
public sealed class PlayerContextSaveGuardTests
{
    /// <summary>
    /// The ways around the old scan, run against a blocked in-memory context: each one writes nothing. Negative control: the
    /// same calls on a player whose saves are on succeed.
    /// </summary>
    /// <param name="savesOff">The player's saves are off.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task EverySaveOfABlockedContextIsRefusedAsync(bool savesOff)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        Assert.That(player.PersistenceContext, Is.InstanceOf<ISaveBlockingContext>(), "the in-memory player context can be blocked");
        if (savesOff)
        {
            player.DisableSavesForTests();
        }

        Assert.That(((ISaveBlockingContext)player.PersistenceContext).SavesBlocked, Is.EqualTo(savesOff));
        var expected = !savesOff;
        var probes = new Dictionary<string, Func<ValueTask<bool>>>
        {
            ["direct"] = () => player.PersistenceContext.SaveChangesAsync(),
            ["null-forgiving"] = () => player.PersistenceContext!.SaveChangesAsync(),
            ["null-conditional"] = async () => await (player.PersistenceContext?.SaveChangesAsync() ?? ValueTask.FromResult(false)).ConfigureAwait(false),
            ["cast"] = () => ((IContext)player.PersistenceContext).SaveChangesAsync(),
            ["as alias"] = () => (player.PersistenceContext as IContext)!.SaveChangesAsync(),
            ["plain alias"] = () =>
            {
                IContext alias;
                alias = player.PersistenceContext;
                return alias.SaveChangesAsync();
            },
            ["helper"] = () => SaveThroughAHelperAsync(player.PersistenceContext),
            ["sync"] = () => ValueTask.FromResult(((HNMO.Persistence.InMemory.InMemoryContext)(object)player.PersistenceContext).SaveChanges()),
            ["gate"] = () => player.SaveOwnContextAsync(),
            ["progress"] = () => player.SaveProgressAsync(),
        };

        foreach (var (name, probe) in probes)
        {
            Assert.That(await probe().ConfigureAwait(false), Is.EqualTo(expected), name);
        }

        var request = new AssetOperationRequest(Guid.NewGuid(), Guid.NewGuid(), "guard-probe", "x", "game", "x", []);
        Assert.That(
            await player.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false),
            Is.EqualTo(savesOff ? AssetCommitStatus.Refused : AssetCommitStatus.Committed),
            "asset commit");
    }

    /// <summary>
    /// The coordinated-coin save (S9 shared accounts) refuses once the player's saves are off, before the shared store is
    /// reached. Negative control: with saves on, the same coin change goes to the store.
    /// </summary>
    /// <param name="savesOff">The player's saves are off.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TheCoordinatedCoinSaveRefusesWhenSavesAreOffAsync(bool savesOff)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var account = new Account { LoginName = "guard-coins-" + Guid.NewGuid().ToString("N")[..8], WCoinC = 10 };
        player.Account = account;
        var store = new Mock<ICoordinatedSharedCoinStore>();
        store.Setup(s => s.AddCoinsAndReportAsync(account.LoginName, It.IsAny<CoinBalances>(), It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult<(CoinBalances Before, CoinBalances After)?>((CoinBalances.Of(account), CoinBalances.Of(account))));
        try
        {
            // The baseline: what the shared store holds.
            Assert.That(await SeasonSharedAccounts.TrySyncCoinsAsync(store.Object, account).ConfigureAwait(false), Is.Not.Null, "precondition");
            account.WCoinC += 5;
            store.Invocations.Clear();
            if (savesOff)
            {
                player.DisableSavesForTests();
            }

            bool saved;
            try
            {
                saved = await SeasonSharedAccounts.SaveWithCoordinatedCoinsAsync(store.Object, player).ConfigureAwait(false);
            }
            catch (Exception) when (!savesOff)
            {
                // The mocked store answers nothing useful; only that it was reached counts here.
                saved = false;
            }

            if (savesOff)
            {
                Assert.That(saved, Is.False);
                Assert.That(store.Invocations, Is.Empty, "the shared store isn't reached");
            }
            else
            {
                Assert.That(store.Invocations, Is.Not.Empty, "negative control: the coin change goes to the shared store");
            }
        }
        finally
        {
            SeasonSharedAccounts.Reset();
        }
    }

    /// <summary>
    /// Minor 5a: <see cref="SeasonSharedAccounts.SaveVipWithCoordinatedCoinsAsync"/> must refuse before touching
    /// canonical storage or local persistence when the player's saves are disabled (<see cref="Player.SavesDisabled"/> /
    /// <see cref="ISaveBlockingContext.SavesBlocked"/>). Negative control: when saves are enabled, the store is reached.
    /// </summary>
    /// <param name="savesOff">Whether the player's saves are disabled.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SaveVipWithCoordinatedCoinsRefusesWhenSavesAreOffAsync(bool savesOff)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var account = new Account { LoginName = "guard-vip-" + Guid.NewGuid().ToString("N")[..8], WCoinC = 500 };
        player.Account = account;
        var store = new Mock<ICoordinatedSharedCoinStore>();
        store.Setup(s => s.FindAsync(account.LoginName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SharedAccount(account.LoginName, string.Empty, string.Empty, string.Empty, AccountState.Normal, null, null, CoinBalances.Of(account)));
        store.Setup(s => s.TryLockOperationAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IAsyncDisposable?)null);

        if (savesOff)
        {
            player.DisableSavesForTests();
        }

        var outcome = await SeasonSharedAccounts.SaveVipWithCoordinatedCoinsAsync(
            store.Object,
            player.PersistenceContext,
            () => player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration),
            account,
            Guid.NewGuid(),
            new CoinBalances(-100, 0, 0),
            "game",
            NullLogger.Instance,
            "s9").ConfigureAwait(false);

        if (savesOff)
        {
            Assert.That(outcome, Is.Not.EqualTo(HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.Saved));
            Assert.That(store.Invocations, Is.Empty, "coordinated VIP save must not reach shared store when saves are off");
        }
        else
        {
            Assert.That(store.Invocations, Is.Not.Empty, "negative control: enabled saves may reach the shared store");
        }
    }

    /// <summary>
    /// <see cref="RemotePlayer"/> handles a received packet through <see cref="Player.HandlePacketExclusiveAsync"/>: once the
    /// player's packets are dropped, a packet reaches no handler. Negative control: with saves on, it does.
    /// </summary>
    /// <param name="savesOff">The player's saves (and packets) are off.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ARemotePlayerHandlesPacketsThroughTheExclusiveGateAsync(bool savesOff)
    {
        var connection = new PacketConnection();
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        var gameContext = new Mock<IGameServerContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(new Mock<IPersistenceContextProvider>().Object);
        gameContext.Setup(c => c.Configuration).Returns(new GameConfiguration());
        gameContext.Setup(c => c.PlugInManager).Returns(manager);
        gameContext.Setup(c => c.LoggerFactory).Returns(new NullLoggerFactory());
        var player = new RemotePlayer(gameContext.Object, connection, default);
        var handler = new CountingHandler();
        player.MainPacketHandler.AddPlugIn(handler, true);
        if (savesOff)
        {
            player.DisableSavesForTests();
        }

        Assert.That(connection.Received, Is.Not.Null, "the remote player listens to the connection");
        await connection.Received!(new ReadOnlySequence<byte>(new byte[] { 0xC1, 0x04, CountingHandler.Code, 0x00 })).ConfigureAwait(false);

        Assert.That(handler.Handled, Is.EqualTo(savesOff ? 0 : 1));
    }

    /// <summary>
    /// K3 round 10 (MF-1 guard), hardened: a save of a player's own persistence context is found by a source scan of the
    /// server (<c>.cs</c> and <c>.razor</c>), whatever its shape (direct, <c>!</c>, <c>?.</c>, a cast, an alias by
    /// <c>as</c>, <c>?.</c>, <c>this.Player.PersistenceContext</c> or a plain assignment, or a helper the context is
    /// passed to which saves). Only the reviewed methods below may do it; an entry which matches nothing fails too.
    /// </summary>
    [Test]
    public void ThePlayersOwnContextIsSavedOnlyThroughTheGate()
    {
        var src = FindServerSource();
        var files = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".razor", StringComparison.Ordinal))
            .Select(file => (Path: Path.GetRelativePath(src, file).Replace('\\', '/'), File: file))
            .Where(file => !file.Path.Split('/').Any(part => part is "obj" or "bin"))
            .Select(file => new OwnContextSaveScanner.SourceFile(file.Path, File.ReadAllText(file.File)))
            .ToList();
        Assert.That(files.Count(file => file.Path.EndsWith(".razor", StringComparison.Ordinal)), Is.GreaterThan(0), "the .razor files are scanned");

        // Each entry: a method which saves a player's own context, and why that is safe.
        var allowed = new Dictionary<(string File, string Method), string>
        {
            [("GameLogic/Player.cs", "SaveOwnContextAsync")] = "the gate itself (SavesDisabled)",
            [("GameLogic/PlayerPersistence.cs", "SaveProgressAsync")] = "gated by SavesDisabled",
            [("GameLogic/Seasons/SeasonSharedAccounts.cs", "SaveWithCoordinatedCoinsAsync")] = "gated by SavesDisabled, called by the progress save",
            [("GameLogic/AssetOperationCommitter.cs", "CommitAsync")] = "gated centrally (Refused when saves are off)",
            [("Web/Shared/Components/Form/ItemTable.razor.cs", "OnCreateClickAsync")] = "the admin panel's own context, not a player's",
            [("Web/Shared/Components/Form/ItemTable.razor.cs", "OnRemoveClickAsync")] = "the admin panel's own context, not a player's",
            [("Web/Shared/Components/MapEditor/MapEditor.razor.cs", "ImportFileSelectedAsync")] = "the map editor's own context, not a player's",
        };

        var findings = OwnContextSaveScanner.Scan(files);
        var offenders = findings.Where(f => !allowed.ContainsKey((f.File, f.Method))).Select(f => f.ToString()).ToList();
        var stale = allowed.Keys.Where(key => !findings.Any(f => (f.File, f.Method) == key)).Select(key => $"{key.File} {key.Method}").ToList();

        Assert.That(offenders, Is.Empty, "saves of a player's own context outside the gate; route them through Player.SaveOwnContextAsync");
        Assert.That(stale, Is.Empty, "allow-list entries which match no save any more; remove them");
    }

    /// <summary>
    /// Each way around the old scan is found by the new one; the negative controls (a context of its own, a helper which
    /// only reads, a comment) aren't.
    /// </summary>
    /// <param name="code">The probe's method body.</param>
    /// <param name="found">Whether the scan finds it.</param>
    [TestCase("await player.PersistenceContext.SaveChangesAsync();", true)]
    [TestCase("await player.PersistenceContext!.SaveChangesAsync();", true)]
    [TestCase("await player.PersistenceContext?.SaveChangesAsync();", true)]
    [TestCase("await ((IContext)player.PersistenceContext).SaveChangesAsync();", true)]
    [TestCase("await (player.PersistenceContext as IContext)!.SaveChangesAsync();", true)]
    [TestCase("await player.PersistenceContext.SaveChangesWithAssetOperationAsync(request);", true)]
    [TestCase("var ctx = player.PersistenceContext as IContext;\n        await ctx!.SaveChangesAsync();", true)]
    [TestCase("var ctx = player?.PersistenceContext;\n        await ctx!.SaveChangesAsync();", true)]
    [TestCase("var ctx = this.Player.PersistenceContext;\n        await ctx.SaveChangesAsync();", true)]
    [TestCase("IContext ctx;\n        ctx = player.PersistenceContext;\n        await ctx.SaveChangesAsync();", true)]
    [TestCase("IContext ctx = (IContext)player.PersistenceContext;\n        await ctx.SaveChangesAsync();", true)]
    [TestCase("if (player.PersistenceContext is IContext ctx)\n        {\n            await ctx.SaveChangesAsync();\n        }", true)]
    [TestCase("await Helper.SaveItAsync(player.PersistenceContext);", true)]
    [TestCase("await Helper.SaveItAsync(\n            player.PersistenceContext!);", true)]
    [TestCase("await new Saver(player.PersistenceContext).RunAsync();", true)]
    [TestCase("using var context = provider.CreateNewPlayerContext(configuration);\n        await context.SaveChangesAsync();", false)]
    [TestCase("var item = player.PersistenceContext.CreateNew<Item>();\n        await Helper.ReadItAsync(player.PersistenceContext);", false)]
    [TestCase("var ctx = player.PersistenceContext;\n        ctx.CreateNew<Item>();", false)]
    [TestCase("// await player.PersistenceContext.SaveChangesAsync();\n        await Task.Yield();", false)]
    public void TheScanFindsEveryShapeOfASave(string code, bool found)
    {
        var probe = new OwnContextSaveScanner.SourceFile(
            "Probe.cs",
            "namespace Probe;\n\npublic class Probe\n{\n    public async Task RunAsync()\n    {\n        " + code + "\n    }\n}\n");
        var helpers = new OwnContextSaveScanner.SourceFile(
            "Helpers.cs",
            """
            namespace Probe;

            public static class Helper
            {
                public static async ValueTask<bool> SaveItAsync(IContext context)
                {
                    return await context.SaveChangesAsync();
                }

                public static async ValueTask<int> ReadItAsync(IContext context)
                {
                    return (await context.GetAsync<Item>()).Count();
                }
            }

            public class Saver
            {
                private readonly IContext _context;

                public Saver(IContext context)
                {
                    this._context = context;
                }

                public ValueTask<bool> RunAsync() => this._context.SaveChangesAsync();
            }
            """);

        var findings = OwnContextSaveScanner.Scan([probe, helpers]).Where(f => f.File == "Probe.cs").ToList();
        Assert.That(findings, found ? Is.Not.Empty : Is.Empty, code);
        if (found)
        {
            Assert.That(findings.Select(f => f.Method), Is.All.EqualTo("RunAsync"), "the finding names its method");
        }
    }

    private static ValueTask<bool> SaveThroughAHelperAsync(IContext context) => context.SaveChangesAsync();

    private static string FindServerSource()
    {
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "src", "HNMO.sln")))
        {
            folder = folder.Parent;
        }

        Assert.That(folder, Is.Not.Null, "the server folder");
        return Path.Combine(folder!.FullName, "src");
    }

    private sealed class CountingHandler : IPacketHandlerPlugIn
    {
        public const byte Code = 0xFE;

        public int Handled { get; private set; }

        public byte Key => Code;

        public bool IsEncryptionExpected => false;

        public ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
        {
            this.Handled++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class PacketConnection : IConnection
    {
        private readonly MemoryStream _output = new();

        public PacketConnection()
        {
            this.Output = PipeWriter.Create(this._output, new StreamPipeWriterOptions(leaveOpen: true));
        }

        public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived
        {
            add => this.Received += value;
            remove => this.Received -= value;
        }

        public event AsyncEventHandler? Disconnected
        {
            add { /* not raised */ }
            remove { /* not raised */ }
        }

        public AsyncEventHandler<ReadOnlySequence<byte>>? Received { get; private set; }

        public Guid Id { get; } = Guid.NewGuid();

        public bool Connected => true;

        public EndPoint? EndPoint => null;

        public EndPoint? LocalEndPoint => null;

        public PipeWriter Output { get; }

        public AsyncLock OutputLock { get; } = new();

        public void AddCaptureSink(IPacketCaptureSink sink)
        {
        }

        public void RemoveCaptureSink(IPacketCaptureSink sink)
        {
        }

        public Task BeginReceiveAsync() => Task.CompletedTask;

        public ValueTask DisconnectAsync() => ValueTask.CompletedTask;

        public void Dispose() => this._output.Dispose();
    }
}

/// <summary>
/// Finds the saves of a player's own persistence context (a <c>PersistenceContext</c> property) in source text: direct
/// calls in any shape, calls through an alias, and calls of a helper or constructor the context is passed to whose body
/// saves. Comments are skipped. A finding names the file, the enclosing method and the line.
/// </summary>
internal static class OwnContextSaveScanner
{
    // Between a context expression and its save: `!`, `?`, `)` (a cast or parentheses), ` as T`.
    private const string Tail = @"(?:\s*(?:!|\?|\)|\bas\s+[\w.<>]+))*";

    // A save call.
    private const string Save = @"\s*\.\s*SaveChanges\w*\s*\(";

    // The start of an expression reaching a PersistenceContext: casts or parentheses, then a member chain (`a.b!.c?.`).
    private const string Head = @"(?:\(\s*[\w.<>]+\s*\)\s*|\(\s*)*(?:\w+\s*[!?]?\s*\.\s*)*";

    private static readonly Regex Direct = new(@"\bPersistenceContext\b" + Tail + Save, RegexOptions.Compiled);

    private static readonly Regex AssignedAlias = new(@"(?<name>\b[A-Za-z_]\w*)\s*=>?\s*" + Head + @"\bPersistenceContext\b(?:\s*!)?(?:\s*\bas\s+[\w.<>]+)?\s*;", RegexOptions.Compiled);

    private static readonly Regex PatternAlias = new(@"\bPersistenceContext\b\s*is\s+[\w.<>]+\s+(?<name>[A-Za-z_]\w*)", RegexOptions.Compiled);

    private static readonly Regex Argument = new(@"(?<=[(,:]\s*)" + Head + @"\bPersistenceContext\b(?:\s*!)?(?:\s*\bas\s+[\w.<>]+)?(?=\s*[,)])", RegexOptions.Compiled);

    private static readonly Regex SaveAnywhere = new(Save, RegexOptions.Compiled);

    // A parameter which can take a player's context.
    private static readonly Regex ContextParameter = new(@"\b(?:IContext|IPlayerContext|EntityFrameworkContextBase|PlayerContext|\w*InMemoryContext)\b", RegexOptions.Compiled);

    private static readonly Regex MemberDeclaration = new(
        @"^\s*(?:\[[^\]]*\]\s*)*(?<modifiers>(?:(?:public|private|protected|internal|static|async|override|virtual|sealed|new|extern|unsafe|partial|readonly|abstract)\s+)*)(?:(?<type>[\w.]+(?:\s*<.+?>)?(?:\[\])?\??)\s+)?(?<name>[A-Za-z_]\w*)\s*(?:<[^()]*?>)?\s*\(",
        RegexOptions.Compiled);

    private static readonly HashSet<string> NotATypeOrName = new(StringComparer.Ordinal)
    {
        "if", "for", "foreach", "while", "switch", "using", "catch", "lock", "return", "await", "new", "nameof", "typeof", "when", "else", "case", "throw", "yield", "var", "is", "in", "out", "ref", "sizeof", "default", "fixed", "checked", "unchecked", "base", "this",
    };

    /// <summary>Scans the files.</summary>
    /// <param name="files">The source files; also the corpus in which helpers are looked up.</param>
    /// <returns>The saves found.</returns>
    public static IReadOnlyList<Finding> Scan(IReadOnlyCollection<SourceFile> files)
    {
        var texts = files.Select(file => (file.Path, Text: StripComments(file.Text))).ToList();
        var findings = new List<Finding>();
        var saves = new Dictionary<(string Name, bool IsConstructor, string? Qualifier), bool>();
        foreach (var (path, text) in texts)
        {
            foreach (Match match in Direct.Matches(text))
            {
                findings.Add(At(path, text, match.Index, "direct save"));
            }

            foreach (var (name, index) in Aliases(text))
            {
                // A field or property alias may be saved anywhere in the file; a local only in the rest of its method.
                var end = name.StartsWith('_') || char.IsUpper(name[0]) ? text.Length : MemberEnd(text, index);
                var save = new Regex(@"\b" + Regex.Escape(name) + @"\b" + Tail + Save);
                foreach (Match match in save.Matches(text[..end], index))
                {
                    findings.Add(At(path, text, match.Index, $"save through the alias '{name}'"));
                }
            }

            foreach (Match match in Argument.Matches(text))
            {
                if (Callee(text, match.Index) is { } callee
                    && (saves.TryGetValue(callee, out var known) ? known : saves[callee] = Saves(texts, callee.Name, callee.IsConstructor, callee.Qualifier)))
                {
                    findings.Add(At(path, text, match.Index, $"passed to '{callee.Name}', which saves"));
                }
            }
        }

        return findings.Distinct().ToList();
    }

    private static IEnumerable<(string Name, int Index)> Aliases(string text)
    {
        foreach (Match match in AssignedAlias.Matches(text))
        {
            var name = match.Groups["name"].Value;
            if (!NotATypeOrName.Contains(name))
            {
                yield return (name, match.Index);
            }
        }

        foreach (Match match in PatternAlias.Matches(text))
        {
            yield return (match.Groups["name"].Value, match.Index);
        }
    }

    // The called method (or constructed type) whose argument list holds the position.
    private static (string Name, bool IsConstructor, string? Qualifier)? Callee(string text, int index)
    {
        var depth = 0;
        for (var i = index - 1; i >= 0; i--)
        {
            switch (text[i])
            {
                case ')':
                    depth++;
                    break;
                case '(' when depth > 0:
                    depth--;
                    break;
                case '(':
                    var j = i - 1;
                    while (j >= 0 && char.IsWhiteSpace(text[j]))
                    {
                        j--;
                    }

                    if (j >= 0 && text[j] == '>')
                    {
                        // Generic arguments.
                        var angle = 0;
                        for (; j >= 0; j--)
                        {
                            angle += text[j] == '>' ? 1 : text[j] == '<' ? -1 : 0;
                            if (angle == 0)
                            {
                                j--;
                                break;
                            }
                        }
                    }

                    var nameEnd = j + 1;
                    while (j >= 0 && (char.IsLetterOrDigit(text[j]) || text[j] == '_'))
                    {
                        j--;
                    }

                    var name = text[(j + 1)..nameEnd];
                    if (name.Length == 0 || NotATypeOrName.Contains(name))
                    {
                        return null;
                    }

                    var before = text[..(j + 1)].TrimEnd();
                    string? qualifier = null;
                    if (before.EndsWith('.'))
                    {
                        var qualifierEnd = before.Length - 1;
                        var k = qualifierEnd - 1;
                        while (k >= 0 && (char.IsLetterOrDigit(before[k]) || before[k] == '_'))
                        {
                            k--;
                        }

                        qualifier = before[(k + 1)..qualifierEnd];
                    }

                    return (name, before.EndsWith("new", StringComparison.Ordinal), qualifier);
                case ';' or '{' or '}':
                    return null;
            }
        }

        return null;
    }

    // Whether a method of that name which takes a context (or, for a constructor, the type of that name) saves anything in
    // its body. A call qualified by a type of the corpus (`Type.Method(`) only looks at that type.
    private static bool Saves(IReadOnlyList<(string Path, string Text)> texts, string name, bool isConstructor, string? qualifier)
    {
        var typeName = isConstructor ? name : qualifier;
        var scopes = new List<string>();
        if (typeName is { Length: > 0 } && char.IsUpper(typeName[0]))
        {
            var type = new Regex(@"\b(?:class|record|struct|interface)\s+" + Regex.Escape(typeName) + @"\b");
            foreach (var (_, text) in texts.Where(t => t.Text.Contains(typeName, StringComparison.Ordinal)))
            {
                scopes.AddRange(type.Matches(text).Select(match => Block(text, match.Index)));
            }
        }

        if (isConstructor)
        {
            return scopes.Any(SaveAnywhere.IsMatch);
        }

        if (scopes.Count == 0)
        {
            scopes.AddRange(texts.Select(t => t.Text));
        }

        var declarations = new Regex(@"(?m)^[^\n=;]*?[\w>\]?]\s+" + Regex.Escape(name) + @"\s*(?:<[^()]*?>)?\s*\(");
        foreach (var text in scopes.Where(t => t.Contains(name, StringComparison.Ordinal)))
        {
            foreach (Match declaration in declarations.Matches(text))
            {
                if (MemberDeclaration.Match(declaration.Value) is not { Success: true } member
                    || member.Groups["name"].Value != name
                    || !member.Groups["type"].Success
                    || NotATypeOrName.Contains(member.Groups["type"].Value)
                    || !ContextParameter.IsMatch(Parameters(text, declaration.Index + declaration.Length - 1)))
                {
                    // Not a declaration, or one which takes no context.
                    continue;
                }

                var body = Block(text, declaration.Index + declaration.Length);
                if (SaveAnywhere.IsMatch(body))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The body after the position: a braced block, or an expression body up to its ';'.
    private static string Block(string text, int index)
    {
        var parens = 0;
        for (var i = index; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '(')
            {
                parens++;
            }
            else if (c == ')')
            {
                parens--;
            }
            else if (parens <= 0 && c == ';')
            {
                return text[index..i];
            }
            else if (parens <= 0 && c == '{')
            {
                var depth = 0;
                for (var j = i; j < text.Length; j++)
                {
                    depth += text[j] == '{' ? 1 : text[j] == '}' ? -1 : 0;
                    if (depth == 0)
                    {
                        return text[index..(j + 1)];
                    }
                }

                return text[index..];
            }
        }

        return text[index..];
    }

    // The end of the member which holds the position: its closing brace.
    private static int MemberEnd(string text, int index)
    {
        var (start, _) = Enclosing(text, index);
        var open = text.IndexOf('{', start);
        if (open < 0 || open > index)
        {
            return text.Length;
        }

        var depth = 0;
        for (var j = open; j < text.Length; j++)
        {
            depth += text[j] == '{' ? 1 : text[j] == '}' ? -1 : 0;
            if (depth == 0)
            {
                return j + 1;
            }
        }

        return text.Length;
    }

    private static Finding At(string path, string text, int index, string kind)
    {
        var line = text.AsSpan(0, index).Count('\n') + 1;
        return new Finding(path, Enclosing(text, index).Name, line, kind);
    }

    // The nearest member (method, constructor, local function or property) declared before the position.
    private static (int Start, string Name) Enclosing(string text, int index)
    {
        var lineStart = index > 0 ? text.LastIndexOf('\n', index - 1) + 1 : 0;
        while (true)
        {
            var lineEnd = text.IndexOf('\n', lineStart);
            var line = text[lineStart..(lineEnd < 0 ? text.Length : lineEnd)];
            if (MemberDeclaration.Match(line) is { Success: true } member
                && !NotATypeOrName.Contains(member.Groups["name"].Value)
                && (member.Groups["type"].Success ? !NotATypeOrName.Contains(member.Groups["type"].Value) : member.Groups["modifiers"].Length > 0)
                && !member.Value.Contains('=', StringComparison.Ordinal))
            {
                return (lineStart, member.Groups["name"].Value);
            }

            if (lineStart == 0)
            {
                return (0, "?");
            }

            lineStart = lineStart >= 2 ? text.LastIndexOf('\n', lineStart - 2) + 1 : 0;
        }
    }

    // The parameter list which starts at the '(' at the position.
    private static string Parameters(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            depth += text[i] == '(' ? 1 : text[i] == ')' ? -1 : 0;
            if (depth == 0)
            {
                return text[open..(i + 1)];
            }
        }

        return text[open..];
    }

    // Comments become spaces (lines are kept, so line numbers stay right). Strings are left alone.
    private static string StripComments(string text)
    {
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return Regex.Replace(text, @"/\*.*?\*/|//[^\n]*|@\*.*?\*@", match => Regex.Replace(match.Value, @"[^\n]", " "), RegexOptions.Singleline);
    }

    /// <summary>A source file.</summary>
    /// <param name="Path">The path relative to the source folder, with '/'.</param>
    /// <param name="Text">The text.</param>
    internal sealed record SourceFile(string Path, string Text);

    /// <summary>A save of a player's own context.</summary>
    /// <param name="File">The file.</param>
    /// <param name="Method">The enclosing method.</param>
    /// <param name="Line">The line.</param>
    /// <param name="Kind">How it saves.</param>
    internal sealed record Finding(string File, string Method, int Line, string Kind)
    {
        /// <inheritdoc />
        public override string ToString() => $"{this.File}:{this.Line} {this.Method}: {this.Kind}";
    }
}
