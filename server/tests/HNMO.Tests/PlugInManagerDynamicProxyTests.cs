// <copyright file="PlugInManagerDynamicProxyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.Views.Login;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Ensures Moq / Castle.DynamicProxy assemblies emitted into <see cref="AppDomain.CurrentDomain"/>
/// are never discovered or instantiated as real plug-ins.
/// </summary>
[TestFixture]
public sealed class PlugInManagerDynamicProxyTests
{
    [Test]
    public void PlugInManager_IgnoresCastleDynamicProxyMockOfViewPlugIn()
    {
        // Emit a dynamic proxy implementing a [PlugIn]-attributed view interface beforehand.
        var mockView = new Mock<IShowLoginResultPlugIn>().Object;
        var proxyAssembly = mockView.GetType().Assembly;
        Assert.That(proxyAssembly.IsDynamic, Is.True);

        var manager = new PlugInManager(configurations: null, NullLoggerFactory.Instance, serviceProvider: null, customConfigReferenceHandler: null);
        Assert.That(manager.KnownPlugInTypes.Any(t => t.Assembly.IsDynamic), Is.False, "Dynamic proxy assemblies must not be discovered as plug-ins.");
        Assert.That(manager.KnownPlugInTypes.Any(t => t == mockView.GetType()), Is.False, "Mock proxy type must not be registered in PlugInManager.");
    }
}
