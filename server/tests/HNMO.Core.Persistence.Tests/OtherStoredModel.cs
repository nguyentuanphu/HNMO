// <copyright file="OtherStoredModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable SA1402, SA1403, SA1649 // Small classes for tests.

namespace HNMO.Persistence.Tests.Other
{
    /// <summary>A stored type of a second assembly, with the same name.</summary>
    public class Thing : Tests.Thing;
}

namespace HNMO.Persistence.Tests.Third
{
    /// <summary>A type below the stored one, with the same name.</summary>
    public class Thing : Stored.Thing;
}
