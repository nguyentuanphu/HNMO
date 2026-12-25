// <copyright file="ConfigurationChangeMediatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Tests.Map;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for <see cref="ConfigurationChangeMediator"/>.</summary>
[TestFixture]
internal sealed class ConfigurationChangeMediatorTests
{
    private readonly List<string> _calls = [];
    private readonly Model.GameConfiguration _configuration = new();
    private TestLogger _logger = null!;
    private ConfigurationChangeMediator _mediator = null!;
    private bool _hasConfiguration;

    /// <summary>Makes the object.</summary>
    [SetUp]
    public void SetUp()
    {
        this._calls.Clear();
        this._logger = new();
        this._hasConfiguration = true;
        this._mediator = new(() => this._hasConfiguration ? this._configuration : null, new MediatorLog(this._logger));
    }

    /// <summary>An object decides when it takes over the new values.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangeAsync()
    {
        var (stored, other) = (new Model.Skill { Id = Guid.NewGuid(), Number = 1 }, new Model.Skill { Id = Guid.NewGuid(), Number = 1 });
        using var first = this._mediator.RegisterObject<Skill, string>(stored, "obj", (apply, config, obj) =>
        {
            this._calls.Add($"{obj} {config.Number}");
            apply();
            this._calls.Add($"{obj} {config.Number}");
            return default;
        });
        using var second = this._mediator.RegisterObject<Skill, string>(other, "other", (_, _, _) => throw new InvalidOperationException());
        await this._mediator.ConfigurationChangedAsync(typeof(Model.Skill), stored.Id, new Model.Skill { Id = stored.Id, Number = 2 }).ConfigureAwait(false);
        Assert.That(this._calls, Is.EqualTo(new[] { "obj 1", "obj 2" }));
        await this._mediator.ConfigurationChangedAsync(typeof(string), stored.Id, "no skill").ConfigureAwait(false);
        await this._mediator.ConfigurationAddedAsync(typeof(Model.Skill), stored.Id, stored).ConfigureAwait(false);
        first.Dispose();
        first.Dispose();
        await this._mediator.ConfigurationChangedAsync(typeof(Model.Skill), stored.Id, new Model.Skill { Id = stored.Id, Number = 3 }).ConfigureAwait(false);
        Assert.That(this._calls, Has.Count.EqualTo(2));
        Assert.That(stored.Number, Is.EqualTo(2));
        Assert.That(this._logger.Messages, Is.Empty);
    }

    /// <summary>Without a function, the values are taken over at once, if that's possible.</summary>
    /// <param name="hasConfiguration">Whether the game runs already.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyValuesAsync([Values] bool hasConfiguration)
    {
        this._hasConfiguration = hasConfiguration;
        var stored = new Model.Skill { Id = Guid.NewGuid(), Number = 1 };
        using var registration = this._mediator.RegisterObject<Skill, string>(stored, "obj");
        await this._mediator.ConfigurationChangedAsync(typeof(Skill), stored.Id, stored).ConfigureAwait(false);
        Assert.That(this._logger.Messages, Is.Empty);
        await this._mediator.ConfigurationChangedAsync(typeof(Skill), stored.Id, new Model.Skill { Id = stored.Id, Number = 2 }).ConfigureAwait(false);
        Assert.That(stored.Number, Is.EqualTo(hasConfiguration ? 2 : 1));
        Assert.That(this._logger.Messages, Has.Count.EqualTo(hasConfiguration ? 0 : 1));
        await this._mediator.ConfigurationRemovedAsync(typeof(Skill), stored.Id).ConfigureAwait(false);
        Assert.That(this._logger.Errors.OfType<Exception>(), Is.Empty);
    }

    /// <summary>A deleted one is told once, and an error doesn't keep it from the others.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeleteAsync()
    {
        var stored = new Model.Skill { Id = Guid.NewGuid(), Number = 1 };
        using var broken = this._mediator.RegisterObject<Skill, string>(stored, "broken", null, (_, _) => throw new InvalidOperationException());
        using var fine = this._mediator.RegisterObject<Skill, string>(stored, "fine", null, (config, obj) =>
        {
            this._calls.Add($"{obj} {config.Number}");
            return default;
        });
        await this._mediator.ConfigurationRemovedAsync(typeof(string), stored.Id).ConfigureAwait(false);
        await this._mediator.ConfigurationRemovedAsync(typeof(Model.Skill), Guid.NewGuid()).ConfigureAwait(false);
        Assert.That(this._calls, Is.Empty);
        await this._mediator.ConfigurationRemovedAsync(typeof(Model.Skill), stored.Id).ConfigureAwait(false);
        await this._mediator.ConfigurationRemovedAsync(typeof(Model.Skill), stored.Id).ConfigureAwait(false);
        Assert.That(this._calls, Is.EqualTo(new[] { "fine 1" }));
        Assert.That(this._logger.Errors.Select(x => x?.GetType()), Is.EqualTo(new[] { typeof(InvalidOperationException) }));
    }

    /// <summary>New ones are told to those who wait for their type.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewAsync()
    {
        using var skills = this._mediator.RegisterForNew<Skill, string>("skills", Note);
        using var items = this._mediator.RegisterForNew<ItemDefinition, string>("items", Note);
        var added = new Model.Skill { Id = Guid.NewGuid() };
        await this._mediator.ConfigurationAddedAsync(typeof(Model.Skill), added.Id, added).ConfigureAwait(false);
        Assert.That(this._calls, Is.EqualTo(new[] { "skills Skill" }));
        await this._mediator.ConfigurationChangedAsync(typeof(Model.Skill), added.Id, added).ConfigureAwait(false);
        await this._mediator.ConfigurationRemovedAsync(typeof(Model.Skill), added.Id).ConfigureAwait(false);
        skills.Dispose();
        await this._mediator.ConfigurationAddedAsync(typeof(Model.Skill), added.Id, added).ConfigureAwait(false);
        Assert.That(this._calls, Has.Count.EqualTo(1));

        ValueTask Note(object config, string obj)
        {
            this._calls.Add($"{obj} {config.GetType().Name}");
            return default;
        }
    }

    private sealed class MediatorLog(ILogger logger) : ILogger<ConfigurationChangeMediator>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => logger.Log(logLevel, eventId, state, exception, formatter);
    }
}
