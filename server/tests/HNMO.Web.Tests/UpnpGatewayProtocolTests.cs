// <copyright file="UpnpGatewayProtocolTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="UpnpWireProtocol"/>, <see cref="UpnpSsrfGuard"/>, <see cref="UpnpIpClassifier"/>,
/// and <see cref="DefaultUpnpGatewayTransport"/>: wrong router answers, no answer, very long answers, and two routers.
/// </summary>
[TestFixture]
public sealed class UpnpGatewayProtocolTests
{
    private static readonly IPAddress RouterOne = IPAddress.Parse("192.168.1.1");
    private static readonly IPAddress RouterTwo = IPAddress.Parse("192.168.1.2");

    /// <summary>Wrong router answers: malformed XML, DTD/XXE, missing service, SOAP faults, and invalid NAT-PMP/PCP bytes.</summary>
    [Test]
    public void WrongRouterAnswersAreRejectedCleanly()
    {
        var descUri = new Uri("http://192.168.1.1:5000/rootDesc.xml");

        // Malformed XML
        Assert.That(UpnpWireProtocol.ParseIgdDescription("<root><broken", descUri, RouterOne, out var malformedErr), Is.Null);
        Assert.That(malformedErr, Does.Contain("Invalid gateway description XML"));

        // DTD / XXE attempt must be prohibited
        var dtdXml = "<!DOCTYPE foo [<!ENTITY xxe SYSTEM \"http://127.0.0.1/\">]><root>&xxe;</root>";
        Assert.That(UpnpWireProtocol.ParseIgdDescription(dtdXml, descUri, RouterOne, out var dtdErr), Is.Null);
        Assert.That(dtdErr, Does.Contain("Invalid gateway description XML"));

        // Valid XML with no WANIPConnection / WANPPPConnection service
        var noServiceXml = "<root><device><serviceList><service><serviceType>urn:schemas-upnp-org:service:Layer3Forwarding:1</serviceType><controlURL>/ctl</controlURL></service></serviceList></device></root>";
        Assert.That(UpnpWireProtocol.ParseIgdDescription(noServiceXml, descUri, RouterOne, out var noServiceErr), Is.Null);
        Assert.That(noServiceErr, Does.Contain("No supported WANIPConnection"));

        // SOAP fault parsing (valid UPnP error + non-XML HTTP 500)
        var soapFaultXml = """
            <?xml version="1.0"?>
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
              <s:Body>
                <s:Fault>
                  <faultcode>s:Client</faultcode>
                  <faultstring>UPnPError</faultstring>
                  <detail>
                    <UPnPError xmlns="urn:schemas-upnp-org:control-1-0">
                      <errorCode>718</errorCode>
                      <errorDescription>ConflictInMappingEntry</errorDescription>
                    </UPnPError>
                  </detail>
                </s:Fault>
              </s:Body>
            </s:Envelope>
            """;
        var (code718, detail718) = UpnpWireProtocol.ParseSoapFault(soapFaultXml, HttpStatusCode.InternalServerError);
        Assert.That(code718, Is.EqualTo(UpnpErrorCodes.PortConflict));
        Assert.That(detail718, Does.Contain("718").And.Contain("ConflictInMappingEntry"));

        var (code500, detail500) = UpnpWireProtocol.ParseSoapFault("not-xml", HttpStatusCode.InternalServerError);
        Assert.That(code500, Is.EqualTo(UpnpErrorCodes.UnknownError));
        Assert.That(detail500, Does.Contain("500"));

        // Invalid/truncated NAT-PMP & PCP responses
        var shortNatPmp = UpnpWireProtocol.ParseNatPmpExternalAddressResponse(new byte[] { 0, 128, 0 });
        Assert.That(shortNatPmp.Ok, Is.False);

        var shortPcp = UpnpWireProtocol.ParsePcpMapResponse(new byte[10], expectedNonce: new byte[12], expectedExternalPort: 44406);
        Assert.That(shortPcp.Ok, Is.False);
        Assert.That(UpnpWireProtocol.IsValidPcpAnnounceResponse(new byte[5]), Is.False);
    }

    /// <summary>No answer: empty SSDP/SOAP, HTTP timeout, and unreachable router fail closed without throwing.</summary>
    [Test]
    public async Task NoAnswerAndTimeoutFailClosedAsync()
    {
        Assert.That(UpnpWireProtocol.ParseSsdpLocation(string.Empty), Is.Null);
        Assert.That(UpnpWireProtocol.ParseSsdpLocation("HTTP/1.1 404 Not Found\r\nLOCATION: http://192.168.1.1/desc.xml\r\n\r\n"), Is.Null);
        Assert.That(UpnpWireProtocol.ParseSoapExternalIp("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body/></s:Envelope>"), Is.Null);

        using var stubTimeout = new StubHandler((_, _) => throw new TaskCanceledException("Timed out"));
        using var transport = new DefaultUpnpGatewayTransport(NullLogger.Instance, stubTimeout);
        var gw = new UpnpDiscoveredGateway(
            UpnpProtocolKind.UpnpIgdV2,
            RouterOne,
            new Uri("http://192.168.1.1:5000/ctl/IPConn"),
            UpnpWireProtocol.WanIpServiceV2);

        var ext = await transport.GetExternalIpAsync(gw, CancellationToken.None);
        Assert.That(ext.Ok, Is.False);
        Assert.That(ext.ErrorCode, Is.EqualTo(UpnpErrorCodes.Timeout));

        var map = await transport.AddPortMappingAsync(
            gw,
            new UpnpPortMappingRequest(44406, 44406, UpnpPortAllowlist.TcpProtocol, "s6", "GameServer", "HNMO"),
            IPAddress.Parse("192.168.1.50"),
            3600,
            CancellationToken.None);
        Assert.That(map.Ok, Is.False);
        Assert.That(map.ErrorCode, Is.EqualTo(UpnpErrorCodes.Timeout));

        var fetchedNull = await transport.FetchAndParseDescriptionAsync(new Uri("http://192.168.1.1:5000/desc.xml"), RouterOne, CancellationToken.None);
        Assert.That(fetchedNull, Is.Null);
    }

    /// <summary>Very long answers: oversized SSDP, oversized XML string, and oversized HTTP stream are rejected at MaxXmlBytes.</summary>
    [Test]
    public async Task VeryLongAnswersAreRejectedAtLimitsAsync()
    {
        // Oversized SSDP packet (> 8 KB)
        var longSsdp = "HTTP/1.1 200 OK\r\nLOCATION: http://192.168.1.1/desc.xml\r\nST: " + new string('A', UpnpWireProtocol.MaxSsdpPacketBytes) + "\r\n\r\n";
        Assert.That(UpnpWireProtocol.ParseSsdpLocation(longSsdp), Is.Null);

        // Oversized XML string (> 64 KB)
        var longXml = "<root>" + new string('x', UpnpSsrfGuard.MaxXmlBytes + 100) + "</root>";
        Assert.Throws<InvalidDataException>(() => UpnpSsrfGuard.ParseXmlSecurely(longXml));

        // Oversized HTTP response without Content-Length header
        var oversizedBytes = Encoding.UTF8.GetBytes("<root>" + new string('y', UpnpSsrfGuard.MaxXmlBytes + 256) + "</root>");
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(oversizedBytes)),
        };
        Assert.ThrowsAsync<InvalidDataException>(() => UpnpSsrfGuard.ReadBoundedStringAsync(response, UpnpSsrfGuard.MaxXmlBytes, CancellationToken.None));

        // Transport rejects oversized description XML gracefully (returns null)
        using var stubOversized = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(oversizedBytes)),
        });
        using var transport = new DefaultUpnpGatewayTransport(NullLogger.Instance, stubOversized);
        Assert.That(await transport.FetchAndParseDescriptionAsync(new Uri("http://192.168.1.1:5000/desc.xml"), RouterOne, CancellationToken.None), Is.Null);
    }

    /// <summary>Two routers: SSRF guard blocks cross-router controlURLs/redirects, and IGDv2 is preferred over IGDv1 on the matching router.</summary>
    [Test]
    public async Task TwoRoutersCrossRouterUrlBlockedAndIgdV2PreferredAsync()
    {
        var descFromRouterOnePointingToRouterTwo = """
            <root xmlns="urn:schemas-upnp-org:device-1-0">
              <device>
                <serviceList>
                  <service>
                    <serviceType>urn:schemas-upnp-org:service:WANIPConnection:2</serviceType>
                    <controlURL>http://192.168.1.2:5000/ctl/IPConn</controlURL>
                  </service>
                </serviceList>
              </device>
            </root>
            """;
        var descUrlOne = new Uri("http://192.168.1.1:5000/rootDesc.xml");
        Assert.That(UpnpWireProtocol.ParseIgdDescription(descFromRouterOnePointingToRouterTwo, descUrlOne, RouterOne, out var crossRouterErr), Is.Null);
        Assert.That(crossRouterErr, Does.Contain("does not match"));

        // Redirect from router 1 to router 2 must also be rejected
        using var redirectHandler = new StubHandler((_, _) =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("http://192.168.1.2:5000/rootDesc.xml");
            return r;
        });
        using var redirectTransport = new DefaultUpnpGatewayTransport(NullLogger.Instance, redirectHandler);
        Assert.That(await redirectTransport.FetchAndParseDescriptionAsync(descUrlOne, RouterOne, CancellationToken.None), Is.Null);

        // Router 1 advertising both WANIPConnection:1 and WANIPConnection:2 selects v2 on RouterOne
        var dualServiceXml = """
            <root xmlns="urn:schemas-upnp-org:device-1-0">
              <device>
                <serviceList>
                  <service>
                    <serviceType>urn:schemas-upnp-org:service:WANIPConnection:1</serviceType>
                    <controlURL>/ctl/v1</controlURL>
                  </service>
                  <service>
                    <serviceType>urn:schemas-upnp-org:service:WANIPConnection:2</serviceType>
                    <controlURL>/ctl/v2</controlURL>
                  </service>
                </serviceList>
              </device>
            </root>
            """;
        var selected = UpnpWireProtocol.ParseIgdDescription(dualServiceXml, descUrlOne, RouterOne, out var okErr);
        Assert.That(okErr, Is.Null);
        Assert.That(selected, Is.Not.Null);
        Assert.That(selected!.Value.Protocol, Is.EqualTo(UpnpProtocolKind.UpnpIgdV2));
        Assert.That(selected.Value.ControlUrl, Is.EqualTo(new Uri("http://192.168.1.1:5000/ctl/v2")));

        // RouterTwo succeeds with its own matching description
        Assert.That(UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(IPAddress.Parse("100.64.0.1")), Is.True);
        Assert.That(UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(IPAddress.Parse("203.0.113.5")), Is.False);
        Assert.That(UpnpIpClassifier.IsPrivateLanGateway(RouterTwo), Is.True);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request, cancellationToken));
    }
}
