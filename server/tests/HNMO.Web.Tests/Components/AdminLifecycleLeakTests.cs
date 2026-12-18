// <copyright file="AdminLifecycleLeakTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using System.ComponentModel;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests for F-17: prevents duplicate event subscriptions in <see cref="TotalOnlineCounter"/> and leaked load tasks/CTS in <see cref="EditBase"/>.
/// </summary>
[TestFixture]
public sealed class AdminLifecycleLeakTests
{
    /// <summary><see cref="TotalOnlineCounter"/> keeps a single subscription per server across repeated parameter updates and unsubscribes on list change and disposal (including null).</summary>
    [Test]
    public void TotalOnlineCounterDoesNotLeakPropertyChangedSubscriptions()
    {
        using var bunit = new BunitContext();
        var s1 = new TrackingServer(0, "GS1");
        var s2 = new TrackingServer(1, "GS2");

        var component = bunit.Render<TotalOnlineCounter>(p => p.Add(c => c.Servers, new List<IManageableServer> { s1 }));
        Assert.That(s1.SubscriberCount, Is.EqualTo(1));

        // Repeated parameter updates with the same server do not stack subscriptions.
        for (var i = 0; i < 4; i++)
        {
            component.Render(p => p.Add(c => c.Servers, new List<IManageableServer> { s1 }));
            Assert.That(s1.SubscriberCount, Is.EqualTo(1));
        }

        // Swapping to a new server list unsubscribes removed servers.
        component.Render(p => p.Add(c => c.Servers, new List<IManageableServer> { s2 }));
        Assert.That(s1.SubscriberCount, Is.EqualTo(0));
        Assert.That(s2.SubscriberCount, Is.EqualTo(1));

        // Disposal unsubscribes remaining servers and tolerates Servers == null.
        component.Render(p => p.Add(c => c.Servers, (IList<IManageableServer>)null!));
        component.Instance.Dispose();
        Assert.That(s2.SubscriberCount, Is.EqualTo(0));
    }

    /// <summary>Calling <see cref="EditBase.RefreshAsync"/> cancels the previous in-flight load CTS cleanly before starting a replacement load.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EditBaseRefreshAsyncCancelsPreviousLoadTokenAsync()
    {
        using var bunit = new BunitContext();
        var provider = new Mock<IPersistenceContextProvider>();
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(d => d.GetContextAsync(It.IsAny<CancellationToken>())).Returns(ValueTask.FromResult(new Mock<IContext>().Object));
        dataSource.Setup(d => d.IsSupporting(It.IsAny<Type>())).Returns(true);
        dataSource.Setup(d => d.GetAll(It.IsAny<Type>())).Returns(new GameConfiguration[] { new() });
        dataSource.Setup(d => d.ForceDiscardChangesAsync()).Returns(ValueTask.CompletedTask);
        dataSource.As<IDataSource>().Setup(d => d.GetContextAsync(It.IsAny<CancellationToken>())).Returns(ValueTask.FromResult(new Mock<IContext>().Object));
        dataSource.As<IDataSource>().Setup(d => d.IsSupporting(It.IsAny<Type>())).Returns(true);
        dataSource.As<IDataSource>().Setup(d => d.GetAll(It.IsAny<Type>())).Returns(new GameConfiguration[] { new() });
        dataSource.As<IDataSource>().Setup(d => d.ForceDiscardChangesAsync()).Returns(ValueTask.CompletedTask);

        bunit.AddAdministratorAuthorization();
        bunit.Services.AddSingleton(provider.Object);
        bunit.Services.AddSingleton(dataSource.Object);
        bunit.Services.AddSingleton<IDataSource>(dataSource.Object);
        bunit.Services.AddSingleton(new Mock<IModalService>().Object);
        bunit.Services.AddSingleton(new LoadingOverlayService());
        bunit.Services.AddSingleton<NavigationHistory>();
        bunit.Services.AddSingleton(new Mock<IToastService>().Object);
        bunit.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        bunit.Services.AddSingleton(NullLogger<TestEditPage>.Instance);
        bunit.JSInterop.Setup<bool>("window.confirm", _ => true).SetResult(true);

        var page = bunit.Render<TestEditPage>();
        await page.Instance.WaitForFirstLoadStartedAsync().ConfigureAwait(false);
        Assert.That(page.Instance.Tokens, Has.Count.EqualTo(1));
        Assert.That(page.Instance.Tokens[0].IsCancellationRequested, Is.False);

        await page.Instance.TriggerRefreshAsync().ConfigureAwait(false);
        await page.Instance.WaitForSecondLoadStartedAsync().ConfigureAwait(false);
        Assert.That(page.Instance.Tokens[0].IsCancellationRequested, Is.True, "Previous load CTS must be cancelled before starting refresh.");
        Assert.That(page.Instance.Tokens, Has.Count.EqualTo(2));
    }

    private sealed class TrackingServer(int id, string description) : IManageableServer
    {
        private PropertyChangedEventHandler? _propertyChanged;

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add => this._propertyChanged += value;
            remove => this._propertyChanged -= value;
        }

        public int SubscriberCount => this._propertyChanged?.GetInvocationList().Length ?? 0;

        public int Id => id;

        public Guid ConfigurationId => Guid.Empty;

        public string Description => description;

        public ServerState ServerState => ServerState.Started;

        public ServerType Type => ServerType.GameServer;

        public int MaximumConnections => 100;

        public int CurrentConnections => 0;

        public ValueTask StartAsync() => ValueTask.CompletedTask;

        public ValueTask ShutdownAsync() => ValueTask.CompletedTask;

        Task IHostedService.StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        Task IHostedService.StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TestEditPage : EditBase
    {
        private readonly TaskCompletionSource _firstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _secondStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _loadCalls;

        public List<CancellationToken> Tokens { get; } = [];

        protected override Type Type => typeof(GameConfiguration);

        public Task WaitForFirstLoadStartedAsync() => this._firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        public Task WaitForSecondLoadStartedAsync() => this._secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        public Task TriggerRefreshAsync() => this.InvokeAsync(this.RefreshAsync);

        protected override async ValueTask LoadOwnerAsync(CancellationToken cancellationToken)
        {
            this.Tokens.Add(cancellationToken);
            var call = Interlocked.Increment(ref this._loadCalls);
            if (call == 1)
            {
                this._firstStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            }
            else if (call == 2)
            {
                this._secondStarted.TrySetResult();
            }
        }
    }
}
