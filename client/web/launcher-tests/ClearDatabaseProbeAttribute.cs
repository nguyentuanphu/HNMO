// <copyright file="ClearDatabaseProbeAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.Launcher.Tests;
using NUnit.Framework;
using NUnit.Framework.Interfaces;

[assembly: ClearDatabaseProbe]

namespace HNMO.Launcher.Tests;

/// <summary>
/// Every launcher registers its question about old characters for the whole process. Without this the next test would ask
/// the database of a launcher which is gone, and pass or fail with the order of the tests.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class ClearDatabaseProbeAttribute : Attribute, ITestAction
{
    public ActionTargets Targets => ActionTargets.Test;

    public void BeforeTest(ITest test)
    {
    }

    public void AfterTest(ITest test) => HNMO.Interfaces.GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
}
