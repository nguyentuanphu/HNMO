// <copyright file="FakeUpdateWithCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;

/// <summary>An update which looks at the data first.</summary>
/// <param name="key">The key.</param>
/// <param name="log">Gets what happens.</param>
[Guid("5B0E2B0C-3F0F-4E65-8B51-7C0E0B1B6A02")]
internal sealed class FakeUpdateWithCheck(Guid key, List<string> log) : FakeUpdate(key, log), IUpdatePreflight
{
    /// <summary>Gets the error of the check.</summary>
    public Exception? CheckError { get; init; }

    /// <summary>Gets what the check was called with.</summary>
    public (IPersistenceContextProvider Provider, GameConfiguration Configuration)? Checked { get; private set; }

    /// <inheritdoc />
    public ValueTask PreflightAsync(IPersistenceContextProvider contextProvider, GameConfiguration gameConfiguration)
    {
        this.Checked = (contextProvider, gameConfiguration);
        this.Note("preflight", this.CheckError);
        return default;
    }
}
