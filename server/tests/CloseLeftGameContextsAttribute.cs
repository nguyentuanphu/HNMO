// <copyright file="CloseLeftGameContextsAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

[assembly: HNMO.Tests.CloseLeftGameContexts]

namespace HNMO.Tests;

using System.Threading;
using HNMO.GameLogic;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;

/// <summary>
/// Closes the game contexts which a test left open before the next one starts. An open context goes on in the background:
/// each second it runs its tasks, and at each change of the hub's switches it checks all of its plug-ins again. With some
/// hundred of them, a test which changes the switches often took minutes, and they read the same static state files which a
/// later test has just opened for itself.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class CloseLeftGameContextsAttribute : Attribute, ITestAction
{
    private static readonly Lock Sync = new();

    // Weak: some tests check that nothing keeps a context alive.
    private static readonly List<(WeakReference<GameContext> Context, ITest Owner)> Created = [];

    static CloseLeftGameContextsAttribute() => GameContext.CreatedForTests = Remember;

    /// <inheritdoc />
    public ActionTargets Targets => ActionTargets.Test | ActionTargets.Suite;

    /// <inheritdoc />
    public void BeforeTest(ITest test)
    {
        List<GameContext> left = [];
        lock (Sync)
        {
            Created.RemoveAll(entry =>
            {
                if (!entry.Context.TryGetTarget(out var context))
                {
                    return true;
                }

                if (IsPartOf(test, entry.Owner))
                {
                    return false;
                }

                left.Add(context);
                return true;
            });
        }

        foreach (var context in left)
        {
            context.Dispose();

            // A server keeps this one, as its game servers may share one plug-in manager; the tests don't.
            context.FeaturePlugIns.Dispose();
        }
    }

    /// <inheritdoc />
    public void AfterTest(ITest test)
    {
        // The clean-up of a test may still use its context, so it is closed when the next one starts.
    }

    private static void Remember(GameContext context)
    {
        var owner = TestExecutionContext.CurrentContext.CurrentTest;
        lock (Sync)
        {
            Created.Add((new WeakReference<GameContext>(context), owner));
        }
    }

    // A context of a fixture's one-time preparation belongs to all of its tests.
    private static bool IsPartOf(ITest? test, ITest owner)
    {
        for (; test is not null; test = test.Parent)
        {
            if (test.Id == owner.Id)
            {
                return true;
            }
        }

        return false;
    }
}
