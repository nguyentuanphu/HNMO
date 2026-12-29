// <copyright file="FakeServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Reflection;
using HNMO.GameServer;
using HNMO.Interfaces;

/// <summary>A server which only notes what is asked of it.</summary>
/// <typeparam name="T">The kind of the server.</typeparam>
internal class FakeServer<T> : DispatchProxy, IAsyncDisposable
    where T : class, IManageableServer
{
    /// <summary>Gets the server for the program.</summary>
    public T Server => (T)(object)this;

    /// <summary>Gets or sets the notes.</summary>
    public List<string> Log { get; set; } = [];

    /// <summary>Gets or sets the number.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the description override; falls back to <c>Server &lt;id&gt;</c> when <c>null</c>.</summary>
    public string? Description { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="Description"/> should be returned verbatim, including <c>null</c>.</summary>
    public bool UseVerbatimDescription { get; set; }

    /// <summary>Gets or sets the identifier of the settings.</summary>
    public Guid ConfigurationId { get; set; }

    /// <summary>Gets a value indicating whether it was freed.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Gets or sets how the state is found.</summary>
    public Func<ServerState> State { get; set; } = () => ServerState.Stopped;

    /// <summary>Gets or sets what happens at the start.</summary>
    public Func<Task> Start { get; set; } = () => Task.CompletedTask;

    /// <summary>Gets or sets what happens at the end.</summary>
    public Func<Task> Shutdown { get; set; } = () => Task.CompletedTask;

    /// <summary>Gets or sets what happens at another call.</summary>
    public Func<bool> Answer { get; set; } = () => false;

    /// <summary>Makes a server.</summary>
    /// <param name="id">The number.</param>
    /// <param name="log">The notes.</param>
    /// <returns>The server.</returns>
    public static FakeServer<T> Make(int id, List<string> log)
    {
        var result = (FakeServer<T>)(object)Create<T, FakeServer<T>>();
        (result.Id, result.Log) = (id, log);
        result.Start = () =>
        {
            result.State = () => ServerState.Started;
            return Task.CompletedTask;
        };
        result.Shutdown = () =>
        {
            result.State = () => ServerState.Stopped;
            return Task.CompletedTask;
        };
        return result;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        this.IsDisposed = true;
        return default;
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        switch (targetMethod!.Name)
        {
            case "get_Id":
                return this.Id;
            case "get_Description":
                return this.UseVerbatimDescription ? this.Description : this.Description ?? $"Server {this.Id}";
            case "get_ConfigurationId":
                return this.ConfigurationId;
            case "get_ServerState":
                return this.State();
            case "Equals":
                return ReferenceEquals(this, args![0]);
        }

        lock (this.Log)
        {
            this.Log.Add($"{this.Id}: {targetMethod.Name} {string.Join(' ', args!)}".TrimEnd());
        }

        return targetMethod.Name switch
        {
            nameof(IManageableServer.StartAsync) => new ValueTask(this.Start()),
            nameof(IManageableServer.ShutdownAsync) => new ValueTask(this.Shutdown()),
            _ when targetMethod.ReturnType == typeof(ValueTask<bool>) => ValueTask.FromResult(this.Answer()),
            _ when targetMethod.ReturnType == typeof(ValueTask) => this.Answer() ? default : ValueTask.CompletedTask,
            _ => null,
        };
    }
}
