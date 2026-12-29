// <copyright file="TlsCertificateExpiryMonitorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="TlsCertificateExpiryMonitor"/> (<c>HVR-110-CERT-EXPIRY</c>).
/// </summary>
[TestFixture]
public sealed class TlsCertificateExpiryMonitorTests
{
    /// <summary>Verifies all 4 expiry states and exact boundary days (31d, 30d, 7d, 0d).</summary>
    [TestCase(31.0, CertificateExpiryState.Valid)]
    [TestCase(30.0, CertificateExpiryState.RenewSoon)]
    [TestCase(7.0, CertificateExpiryState.Critical)]
    [TestCase(0.0, CertificateExpiryState.Expired)]
    [TestCase(-2.0, CertificateExpiryState.Expired)]
    public void Evaluate_ClassifiesAllStatesAndBoundariesWithLocalizedGuidance(double daysOffset, CertificateExpiryState expected)
    {
        var now = new DateTimeOffset(2026, 12, 30, 3, 0, 0, TimeSpan.Zero);
        var cert = new TlsCertificateDescriptor("play.hnmo.example", now.AddDays(daysOffset), "Let's Encrypt");

        var eval = TlsCertificateExpiryMonitor.Evaluate(cert, now);

        Assert.That(eval.State, Is.EqualTo(expected));
        Assert.That(eval.MessageEn, Is.Not.Empty);
        Assert.That(eval.MessageVi, Is.Not.Empty);

        if (expected == CertificateExpiryState.Valid)
        {
            Assert.That(eval.GuidanceEn, Is.Null);
            Assert.That(eval.GuidanceVi, Is.Null);
        }
        else
        {
            Assert.That(eval.GuidanceEn, Is.Not.Null.And.Not.Empty);
            Assert.That(eval.GuidanceVi, Is.Not.Null.And.Not.Empty);
        }
    }
}
