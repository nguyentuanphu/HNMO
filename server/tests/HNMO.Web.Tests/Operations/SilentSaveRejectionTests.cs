// <copyright file="SilentSaveRejectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Moq;

/// <summary>
/// Verifies that admin operations fail loudly with <see cref="AdminOperationException"/> instead of
/// reporting success when <see cref="IContext.SaveChangesAsync"/> returns <c>false</c>.
/// </summary>
[TestFixture]
public sealed class SilentSaveRejectionTests
{
    /// <summary>
    /// Verifies <see cref="ServerSettingsOperations.SaveAsync"/> throws when <c>SaveChangesAsync</c> returns <c>false</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ServerSettingsSave_WhenSaveReturnsFalse_ThrowsAdminOperationExceptionAsync()
    {
        var inner = new InMemoryPersistenceContextProvider();
        using (var setup = inner.CreateNewContext())
        {
            var gs = setup.CreateNew<GameServerDefinition>();
            gs.ServerID = 1;
            gs.Description = "Test";
            gs.ExperienceRate = 1.0f;
            gs.ServerConfiguration = setup.CreateNew<GameServerConfiguration>();
            gs.ServerConfiguration.MaximumPlayers = 100;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var failingProvider = FailingSavePersistenceProviderProxy.Wrap(inner);
        var executor = AdminOperationTestServices.CreateExecutor();
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns([]);
        var ops = new ServerSettingsOperations(failingProvider, servers.Object, executor);

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SaveAsync(
                new ServerSettingsModel
                {
                    ServerId = 1,
                    Description = "Updated",
                    ExperienceRate = 2.0f,
                    DropRate = 1.0f,
                    ZenRate = 1.0f,
                    MaximumPlayers = 200,
                },
                CancellationToken.None).ConfigureAwait(false));

        Assert.That(ex, Is.Not.Null);
    }

    private class FailingSavePersistenceProviderProxy : DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;

        public static IPersistenceContextProvider Wrap(IPersistenceContextProvider inner)
        {
            var proxy = Create<IPersistenceContextProvider, FailingSavePersistenceProviderProxy>();
            ((FailingSavePersistenceProviderProxy)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(this._inner, args);
            if (result is IContext ctx)
            {
                return FailingSaveContextProxy.Wrap(ctx);
            }

            return result;
        }
    }

    private class FailingSaveContextProxy : DispatchProxy
    {
        private IContext _inner = null!;

        public static IContext Wrap(IContext inner)
        {
            var proxy = Create<IContext, FailingSaveContextProxy>();
            ((FailingSaveContextProxy)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IContext.SaveChangesAsync))
            {
                return ValueTask.FromResult(false);
            }

            try
            {
                return targetMethod.Invoke(this._inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner);
                throw;
            }
        }
    }
}
