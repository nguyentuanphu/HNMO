// <copyright file="PlugInDynamicProxyTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.PlugIns.Tests;

using System.ComponentModel;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.Tests;

/// <summary>
/// Tests for the Roslyn-free <see cref="PlugInDynamicProxy"/> fallback.
/// </summary>
[TestFixture]
public class PlugInDynamicProxyTest
{
    /// <summary>
    /// A sample runtime-only async plugin interface.
    /// </summary>
    [PlugInPoint("Dynamic async test", "Bar")]
    public interface IDynamicAsyncPlugIn
    {
        /// <summary>
        /// An async method returning <see cref="ValueTask"/>.
        /// </summary>
        /// <param name="args">Cancelable event args.</param>
        /// <returns>A value task.</returns>
        ValueTask ExecuteAsync(CancelEventArgs args);
    }

    /// <summary>
    /// A sample runtime-only <see cref="Task"/> plugin interface.
    /// </summary>
    [PlugInPoint("Dynamic task test", "Bar")]
    public interface IDynamicTaskPlugIn
    {
        /// <summary>
        /// An async method returning <see cref="Task"/>.
        /// </summary>
        /// <param name="count">A value type parameter to verify boxing.</param>
        /// <returns>A task.</returns>
        Task RunAsync(int count);
    }

    /// <summary>
    /// Tests synchronous dispatch, inactive plugins, and <see cref="CancelEventArgs"/> short-circuiting.
    /// </summary>
    [Test]
    public async ValueTask SynchronousDispatchAndCancelWorkAsync()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var proxy = PlugInDynamicProxy.GenerateProxy<IExamplePlugIn>(manager);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var args = new MyEventArgs();

        var firstMock = new Mock<IExamplePlugIn>();
        var secondMock = new Mock<IExamplePlugIn>();
        var inactiveMock = new Mock<IExamplePlugIn>();

        firstMock.Setup(p => p.DoStuff(player, "cmd", args)).Callback(() => args.Cancel = true).Verifiable();
        proxy.AddPlugIn(inactiveMock.Object, false);
        proxy.AddPlugIn(firstMock.Object, true);
        proxy.AddPlugIn(secondMock.Object, true);

        ((IExamplePlugIn)proxy).DoStuff(player, "cmd", args);

        firstMock.VerifyAll();
        secondMock.VerifyNoOtherCalls();
        inactiveMock.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests <see cref="ValueTask"/> and <see cref="Task"/> dispatch including value-type parameters.
    /// </summary>
    [Test]
    public async ValueTask AsynchronousDispatchWorksAsync()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var vtProxy = PlugInDynamicProxy.GenerateProxy<IDynamicAsyncPlugIn>(manager);
        var firstVt = new Mock<IDynamicAsyncPlugIn>();
        var secondVt = new Mock<IDynamicAsyncPlugIn>();
        var args = new CancelEventArgs();
        firstVt.Setup(p => p.ExecuteAsync(args)).Returns(ValueTask.CompletedTask).Verifiable();
        secondVt.Setup(p => p.ExecuteAsync(args)).Returns(ValueTask.CompletedTask).Verifiable();
        vtProxy.AddPlugIn(firstVt.Object, true);
        vtProxy.AddPlugIn(secondVt.Object, true);

        await ((IDynamicAsyncPlugIn)vtProxy).ExecuteAsync(args).ConfigureAwait(false);
        firstVt.VerifyAll();
        secondVt.VerifyAll();

        var taskProxy = PlugInDynamicProxy.GenerateProxy<IDynamicTaskPlugIn>(manager);
        var taskMock = new Mock<IDynamicTaskPlugIn>();
        taskMock.Setup(p => p.RunAsync(42)).Returns(Task.CompletedTask).Verifiable();
        taskProxy.AddPlugIn(taskMock.Object, true);

        await ((IDynamicTaskPlugIn)taskProxy).RunAsync(42).ConfigureAwait(false);
        taskMock.VerifyAll();
    }

    /// <summary>
    /// Tests argument validation parity for non-interfaces, missing attribute, and unsupported return types.
    /// </summary>
    [Test]
    public void InvalidInterfacesThrowArgumentException()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        Assert.Throws<ArgumentException>(() => PlugInDynamicProxy.GenerateProxy<ExamplePlugIn>(manager));
        Assert.Throws<ArgumentException>(() => PlugInDynamicProxy.GenerateProxy<ICloneable>(manager));
        Assert.Throws<ArgumentException>(() => PlugInDynamicProxy.GenerateProxy<PlugInProxyTypeGeneratorTest.IUnsupportedPlugIn>(manager));
    }

    /// <summary>
    /// Tests that sync and Task-returning dynamic proxies snapshot active plugins and isolate exceptions.
    /// </summary>
    [Test]
    public async ValueTask SyncAndTaskDispatchIsolateExceptionsAndAllowReentrancyAsync()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var syncProxy = PlugInDynamicProxy.GenerateProxy<IExamplePlugIn>(manager);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var args = new MyEventArgs();

        var firstSync = new Mock<IExamplePlugIn>();
        var secondSync = new Mock<IExamplePlugIn>();
        firstSync.Setup(p => p.DoStuff(player, "cmd", args)).Throws(new InvalidOperationException("sync boom"));
        secondSync.Setup(p => p.DoStuff(player, "cmd", args)).Verifiable();
        syncProxy.AddPlugIn(firstSync.Object, true);
        syncProxy.AddPlugIn(secondSync.Object, true);

        ((IExamplePlugIn)syncProxy).DoStuff(player, "cmd", args);
        secondSync.VerifyAll();

        var taskProxy = PlugInDynamicProxy.GenerateProxy<IDynamicTaskPlugIn>(manager);
        var firstTask = new Mock<IDynamicTaskPlugIn>();
        var secondTask = new Mock<IDynamicTaskPlugIn>();
        firstTask.Setup(p => p.RunAsync(7)).Returns(Task.FromException(new InvalidOperationException("async boom")));
        secondTask.Setup(p => p.RunAsync(7)).Returns(Task.CompletedTask).Verifiable();
        taskProxy.AddPlugIn(firstTask.Object, true);
        taskProxy.AddPlugIn(secondTask.Object, true);

        await ((IDynamicTaskPlugIn)taskProxy).RunAsync(7).ConfigureAwait(false);
        secondTask.VerifyAll();
    }
}
