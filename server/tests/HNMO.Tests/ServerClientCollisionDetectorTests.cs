// <copyright file="ServerClientCollisionDetectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Startup;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="ServerClientCollisionDetector"/> (<c>HVR-110-W3-CUSTOM-BRANDING</c>).
/// </summary>
[TestFixture]
public sealed class ServerClientCollisionDetectorTests
{
    /// <summary>Verifies same-folder Server+Client collision detection and EN/VI guidance.</summary>
    [Test]
    public void Evaluate_DetectsServerClientCollisionAndEmitsEnViGuidance()
    {
        var serverOnly = ServerClientCollisionDetector.Evaluate(hasServerArtifacts: true, hasClientArtifacts: false, "ServerDir");
        Assert.That(serverOnly.HasCollision, Is.False);

        var clientOnly = ServerClientCollisionDetector.Evaluate(hasServerArtifacts: false, hasClientArtifacts: true, "ClientDir");
        Assert.That(clientOnly.HasCollision, Is.False);

        var collided = ServerClientCollisionDetector.Evaluate(hasServerArtifacts: true, hasClientArtifacts: true, "SharedDir");
        Assert.That(collided.HasCollision, Is.True);
        Assert.That(collided.MessageEn, Does.Contain("separate folder"));
        Assert.That(collided.MessageVi, Does.Contain("thư mục riêng"));
    }
}
