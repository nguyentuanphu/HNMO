// <copyright file="OtherServers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using System.Reflection;
using HNMO.Interfaces;

/// <summary>The servers for guilds, logins and friends. They log each call, and give the answers of the test.</summary>
internal sealed class OtherServers
{
    private OtherServers()
    {
        this.Guilds = this.Make<IGuildServer>();
        this.Logins = this.Make<ILoginServer>();
        this.Friends = this.Make<IFriendServer>();
        this.Events = this.Make<IEventPublisher>();
    }

    /// <summary>Gets the server for guilds.</summary>
    public IGuildServer Guilds { get; }

    /// <summary>Gets the server for logins.</summary>
    public ILoginServer Logins { get; }

    /// <summary>Gets the server for friends.</summary>
    public IFriendServer Friends { get; }

    /// <summary>Gets what tells the servers about events.</summary>
    public IEventPublisher Events { get; }

    /// <summary>Gets the calls.</summary>
    public List<string> Log { get; } = [];

    /// <summary>Gets the answers by the name of the method. Without one, it's the default value.</summary>
    public Dictionary<string, Func<object?[], object?>> Answers { get; } = [];

    /// <summary>Makes the servers.</summary>
    /// <returns>The servers.</returns>
    public static OtherServers Create() => new();

    /// <summary>Gets the calls since the last time.</summary>
    /// <returns>The calls.</returns>
    public string[] TakeLog()
    {
        string[] result = [.. this.Log];
        this.Log.Clear();
        return result;
    }

    private T Make<T>()
        where T : class
    {
        var result = DispatchProxy.Create<T, Proxy>();
        ((Proxy)(object)result).Owner = this;
        return result;
    }

    /// <summary>One of the servers.</summary>
    internal class Proxy : DispatchProxy
    {
        /// <summary>Gets or sets whose server it is.</summary>
        public OtherServers Owner { get; set; } = null!;

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            lock (this.Owner.Log)
            {
                this.Owner.Log.Add($"{targetMethod!.Name} {string.Join(' ', args!)}".Trim());
            }

            var type = targetMethod.ReturnType;
            var answer = this.Owner.Answers.GetValueOrDefault(targetMethod.Name)?.Invoke(args!);
            if (!type.IsGenericType)
            {
                var end = answer as Task ?? Task.CompletedTask;
                return type == typeof(ValueTask) ? new ValueTask(end) : end;
            }

            var value = type.GetGenericArguments()[0];
            answer ??= value.IsValueType ? Activator.CreateInstance(value) : null;
            if (answer is Task task)
            {
                // The answer comes later.
                return type.GetGenericTypeDefinition() == typeof(Task<>) ? task : type.GetConstructor([typeof(Task<>).MakeGenericType(value)])!.Invoke([task]);
            }

            return type.GetGenericTypeDefinition() == typeof(ValueTask<>)
                ? type.GetConstructor([value])!.Invoke([answer])
                : typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(value).Invoke(null, [answer]);
        }
    }
}
