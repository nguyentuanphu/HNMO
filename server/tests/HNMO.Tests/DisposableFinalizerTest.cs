// <copyright file="DisposableFinalizerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using HNMO.GameLogic;
using HNMO.GameServer.RemoteView;
using HNMO.Web.Map;

/// <summary>
/// Tests the classes which are based on <see cref="Disposable"/>: its finalizer calls <c>Dispose(false)</c>, which must
/// neither touch other objects nor throw, whatever the state of the object is.
/// </summary>
[TestFixture]
public class DisposableFinalizerTest
{
    private static IEnumerable<Type> DisposableTypes =>
        new[] { typeof(Disposable).Assembly, typeof(RemotePlayer).Assembly, typeof(ObservableGameServerAdapter).Assembly }
            .Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: false, ContainsGenericParameters: false } && type.IsSubclassOf(typeof(Disposable)));

    /// <summary>
    /// Tests that the release without managed resources never throws, even when the constructor didn't finish.
    /// </summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(DisposableTypes))]
    public void ReleaseByTheFinalizerNeverThrows(Type type)
    {
        var instance = RuntimeHelpers.GetUninitializedObject(type);
        GC.SuppressFinalize(instance);
        var dispose = type.GetMethod("Dispose", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(bool)]);

        Assert.That(dispose, Is.Not.Null);
        Assert.That(() => dispose!.Invoke(instance, [false]), Throws.Nothing);
    }
}
