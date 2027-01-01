// <copyright file="RealmProcess.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;

/// <summary>A season as a process of its own (HNMO.RealmProbe): it gets commands and answers with JSON.</summary>
internal sealed class RealmProcess : IDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _errors = new();

    /// <summary>Initializes a new instance of the <see cref="RealmProcess"/> class.</summary>
    /// <param name="name">The name of the season, for messages.</param>
    /// <param name="database">The database of the season.</param>
    /// <param name="environment">The environment variables; others of the game are removed.</param>
    /// <param name="folder">The folder it works in.</param>
    public RealmProcess(string name, string database, IReadOnlyDictionary<string, string> environment, string folder)
    {
        this.Name = name;
        this.Database = database;
        var baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var probe = Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "HNMO.RealmProbe", "bin", Path.GetFileName(baseDirectory), "HNMO.RealmProbe.dll"));
        Assert.That(File.Exists(probe), $"the program of a season is not built: {probe}");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = folder };
        start.ArgumentList.Add(probe);
        foreach (var variable in start.Environment.Keys.Where(key => key.StartsWith("HNMO_", StringComparison.Ordinal)).ToList())
        {
            start.Environment.Remove(variable);
        }

        foreach (var (key, value) in environment)
        {
            start.Environment[key] = value;
        }

        this._process = Process.Start(start)!;
        this._process.ErrorDataReceived += (_, line) => this._errors.Enqueue(line.Data ?? string.Empty);
        this._process.BeginErrorReadLine();
    }

    /// <summary>Gets the name of the season.</summary>
    public string Name { get; }

    /// <summary>Gets the name of the database of the season.</summary>
    public string Database { get; }

    /// <summary>Waits until the season runs.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public Task WaitForStartAsync(CancellationToken cancellationToken) => this.ReadAnswerAsync(cancellationToken);

    /// <summary>Gives the season a command.</summary>
    /// <param name="command">The command and its values, separated by spaces.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The answer.</returns>
    public async Task<JsonElement> AskAsync(string command, CancellationToken cancellationToken)
    {
        await this._process.StandardInput.WriteLineAsync(command.AsMemory(), cancellationToken).ConfigureAwait(false);
        await this._process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        var answer = await this.ReadAnswerAsync(cancellationToken).ConfigureAwait(false);
        if (answer.TryGetProperty("error", out var error) && !answer.TryGetProperty("result", out _))
        {
            throw new InvalidOperationException($"{this.Name}, {command}: {error}");
        }

        return answer;
    }

    /// <summary>Kills the season, if it still runs.</summary>
    public void Dispose()
    {
        if (!this._process.HasExited)
        {
            this._process.Kill(entireProcessTree: true);
            this._process.WaitForExit();
        }
    }

    private async Task<JsonElement> ReadAnswerAsync(CancellationToken cancellationToken)
    {
        while (await this._process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.StartsWith(">> ", StringComparison.Ordinal))
            {
                using var document = JsonDocument.Parse(line.AsMemory(3));
                return document.RootElement.Clone();
            }
        }

        throw new IOException($"The season {this.Name} ended: {string.Join(Environment.NewLine, this._errors)}");
    }
}
