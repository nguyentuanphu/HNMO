// <copyright file="ConfigurationChangeHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for <see cref="ConfigurationChangeHandler"/>.</summary>
[TestFixture]
internal sealed class ConfigurationChangeHandlerTests : IConnectServerInstanceManager, IConfigurationChangeMediatorListener
{
    private readonly List<string> _log = [];
    private PlugInManager _plugIns = null!;
    private ConfigurationChangeHandler _handler = null!;
    private bool _isRestarting;

    /// <summary>A place for a plug-in.</summary>
    [Guid("6F0B1C5A-54B5-4D9D-A6B9-7F5A2D3E4C01")]
    [PlugInPoint("Test", "Test")]
    internal interface ITestPlugIn;

    /// <summary>Makes the object.</summary>
    [SetUp]
    public void SetUp()
    {
        this._log.Clear();
        this._isRestarting = false;
        this._plugIns = new(null, NullLoggerFactory.Instance, new ServiceContainer(), null);
        this._plugIns.RegisterPlugIn<ITestPlugIn, TestPlugIn>();
        this._plugIns.PlugInConfigurationChanged += (_, _) => this._log.Add("configured");
        this._handler = new(this, this._plugIns, NullLogger<ConfigurationChangeHandler>.Instance, this);
    }

    /// <summary>A changed connect server starts all of them again, also if they do that already.</summary>
    /// <param name="isRestarting">Whether they restart already.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConnectServerAsync([Values] bool isRestarting)
    {
        this._isRestarting = isRestarting;
        await this._handler.ConfigurationChangedAsync(typeof(ConnectServerDefinition), Guid.Empty, new Persistence.BasicModel.ConnectServerDefinition()).ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(new[] { "restart", "changed ConnectServerDefinition" }));
    }

    /// <summary>A plug-in gets its settings and starts or ends at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlugInAsync()
    {
        var (type, id) = (typeof(PlugInConfiguration), typeof(TestPlugIn).GUID);
        await this._handler.ConfigurationChangedAsync(type, Guid.NewGuid(), new PlugInConfiguration { TypeId = id, IsActive = false }).ConfigureAwait(false);
        Assert.That(this._plugIns.IsPlugInActive(id), Is.False);
        await this._handler.ConfigurationAddedAsync(type, Guid.NewGuid(), new PlugInConfiguration { TypeId = id, IsActive = true }).ConfigureAwait(false);
        Assert.That(this._plugIns.IsPlugInActive(id), Is.True);
        await this._handler.ConfigurationRemovedAsync(type, id).ConfigureAwait(false);
        Assert.That(this._plugIns.IsPlugInActive(id), Is.False);
        Assert.That(this._log, Is.EqualTo(new[] { "configured", "changed PlugInConfiguration", "configured", "added PlugInConfiguration", "removed PlugInConfiguration" }));
    }

    /// <summary>Without game servers which listen, nothing else happens.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NobodyListensAsync()
    {
        var handler = new ConfigurationChangeHandler(this, this._plugIns, NullLogger<ConfigurationChangeHandler>.Instance);
        await handler.ConfigurationChangedAsync(typeof(string), Guid.Empty, "x").ConfigureAwait(false);
        await handler.ConfigurationAddedAsync(typeof(string), Guid.Empty, "x").ConfigureAwait(false);
        await handler.ConfigurationRemovedAsync(typeof(string), Guid.Empty).ConfigureAwait(false);
        Assert.That(this._log, Is.Empty);
    }

    /// <inheritdoc />
    public Task RestartAllAsync(CancellationToken cancellationToken)
    {
        this._log.Add("restart");
        return this._isRestarting ? Task.FromException(new RestartInProgressException()) : Task.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask InitializeConnectServerAsync(Guid connectServerDefinitionId) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask RemoveConnectServerAsync(Guid connectServerDefinitionId) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration) => this.Note($"changed {type.Name}");

    /// <inheritdoc />
    public ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration) => this.Note($"added {type.Name}");

    /// <inheritdoc />
    public ValueTask ConfigurationRemovedAsync(Type type, Guid id) => this.Note($"removed {type.Name}");

    private ValueTask Note(string text)
    {
        this._log.Add(text);
        return default;
    }

    /// <summary>A plug-in.</summary>
    [Guid("6F0B1C5A-54B5-4D9D-A6B9-7F5A2D3E4C02")]
    [PlugIn]
    internal sealed class TestPlugIn : ITestPlugIn;
}
