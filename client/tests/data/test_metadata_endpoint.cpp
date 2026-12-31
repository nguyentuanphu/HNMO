// Tracker i173: the desktop client reads the host's metadata over HTTPS only. These cases check the rules without a
// network: the endpoint settings (WebScheme, WebPort, WebCaFile, the host), the libcurl policy as data, the refresh's
// use of the endpoint, and the metadata parsers' limits. tests/data/test_metadata_transport.cpp runs real requests.
//
// Each case name starts with its row in the i173 test matrix (T01..T48).

#include "stdafx.h"

#include "doctest.h"

#include "Data/GameConfig/GameConfigValidation.h"
#include "GameLogic/SeasonNine/MetadataEndpoint.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"

#include <string>
#include <vector>

using namespace GameLogic::SeasonNine;

namespace
{
constexpr const char* kSeasons = R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 44506, "arena": null}})";
constexpr const char* kWebsiteS9 = R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}],
                                      "servers": [{"id": 0}]})";

MetadataEndpoint Resolve(const std::string& host, const std::string& scheme, int port, const std::string& caFile = "",
                         bool (*fileExists)(const std::string&) = nullptr)
{
    MetadataEndpointSettings settings;
    settings.host = host;
    settings.scheme = scheme;
    settings.port = port;
    settings.caFile = caFile;
    return ResolveMetadataEndpoint(settings, fileExists);
}

bool FileThere(const std::string&)
{
    return true;
}

bool FileMissing(const std::string&)
{
    return false;
}

struct RecordingFetcher
{
    std::vector<std::string> urls;
    RealmFailureKind failWith = RealmFailureKind::None;

    HttpGetFn Fn()
    {
        return [this](const std::string& url, long) -> HttpFetchResult {
            urls.push_back(url);
            if (failWith != RealmFailureKind::None)
            {
                return {false, 0, failWith, ""};
            }
            if (url.find("/data/seasons.json") != std::string::npos)
            {
                return {true, 200, RealmFailureKind::None, kSeasons};
            }
            return {true, 200, RealmFailureKind::None, kWebsiteS9};
        };
    }
};
} // namespace

TEST_CASE("T01 WebScheme missing or empty means https [data][i173]")
{
    WebScheme scheme = WebScheme::Http;
    CHECK(ParseWebScheme("", scheme));
    CHECK(scheme == WebScheme::Https);
    CHECK(ParseWebScheme("   ", scheme));
    CHECK(scheme == WebScheme::Https);
    const auto endpoint = Resolve("play.example.com", "", 0);
    REQUIRE(endpoint.ok);
    CHECK(endpoint.scheme == WebScheme::Https);
    CHECK(endpoint.BaseUrl() == "https://play.example.com:443");
}

TEST_CASE("T02 WebScheme accepts https and http in any case [data][i173]")
{
    WebScheme scheme = WebScheme::Http;
    CHECK(ParseWebScheme("HTTPS", scheme));
    CHECK(scheme == WebScheme::Https);
    CHECK(ParseWebScheme(" Http ", scheme));
    CHECK(scheme == WebScheme::Http);
}

TEST_CASE("T03 WebScheme refuses anything else [data][i173]")
{
    for (const char* bad : {"ftp", "https://", "file", "ws", "wss", "httpss", "h ttp", "tls"})
    {
        CAPTURE(bad);
        WebScheme scheme = WebScheme::Https;
        CHECK_FALSE(ParseWebScheme(bad, scheme));
        const auto endpoint = Resolve("play.example.com", bad, 443);
        CHECK_FALSE(endpoint.ok);
        CHECK(endpoint.error == MetadataEndpointError::BadScheme);
        CHECK(endpoint.BaseUrl().empty());
    }
}

TEST_CASE("T04 WebPort missing gives 443 for https and 8080 for http [data][i173]")
{
    CHECK(Resolve("play.example.com", "https", 0).port == 443);
    CHECK(Resolve("localhost", "http", 0).port == 8080);
}

TEST_CASE("T05 WebPort set is used as written, 1 and 65535 included [data][i173]")
{
    CHECK(Resolve("play.example.com", "https", 8443).BaseUrl() == "https://play.example.com:8443");
    CHECK(Resolve("play.example.com", "https", 1).port == 1);
    CHECK(Resolve("play.example.com", "https", 65535).port == 65535);
}

TEST_CASE("T06 WebPort outside 1..65535 is refused, not replaced [data][i173]")
{
    for (const int bad : {-1, 65536, 70000, -65535})
    {
        CAPTURE(bad);
        const auto endpoint = Resolve("play.example.com", "https", bad);
        CHECK_FALSE(endpoint.ok);
        CHECK(endpoint.error == MetadataEndpointError::BadPort);
    }
}

TEST_CASE("T07 config.ini WebPort text is read strictly [data][i173]")
{
    using GameConfigValidation::ParseWebPort;
    CHECK(ParseWebPort(L"") == 0);
    CHECK(ParseWebPort(L"   ") == 0);
    CHECK(ParseWebPort(L"443") == 443);
    CHECK(ParseWebPort(L" 8080 ") == 8080);
    CHECK(ParseWebPort(L"65535") == 65535);
    CHECK(ParseWebPort(L"65536") == -1);
    CHECK(ParseWebPort(L"-1") == -1);
    CHECK(ParseWebPort(L"80a") == -1);
    CHECK(ParseWebPort(L"abc") == -1);
    CHECK(ParseWebPort(L"4 43") == -1);
    CHECK(ParseWebPort(L"1234567") == -1);
}

TEST_CASE("T08 valid host names and addresses are accepted [data][i173]")
{
    for (const char* good : {"play.example.com", "localhost", "a", "xn--bcher-kva.example", "my-host.example",
                             "1.2.3.4", "0.0.0.0", "255.255.255.255", "2001:db8::1", "[2001:db8::1]", "::", "::1",
                             "[::1]", "::ffff:1.2.3.4", "1:2:3:4:5:6:7:8", "fe80::", "host1.example2"})
    {
        CAPTURE(good);
        CHECK(IsValidMetadataHost(good));
    }
    const std::string label63(63, 'a');
    CHECK(IsValidMetadataHost(label63 + ".example"));
}

TEST_CASE("T09 invalid host names and addresses are refused [data][i173]")
{
    for (const char* bad : {"", " ", "play example.com", "a..b", ".a", "a.", "-a.com", "a-.com", "a_b.com",
                            "http://x", "x/y", "x:80", "user@host", "host?x", "host#x", "1.2.3", "4294967295",
                            "256.1.1.1", "01.2.3.4", "1.2.3.4.5", "1.2.3.", "[::1", "::1]", "fe80::1%eth0",
                            "1:2:3:4:5:6:7:8:9", "1::2::3", ":1:2", "1:2:", "12345::", "[1.2.3.4]", "g::1",
                            "1:2:3:4:5:6:7::8:9"})
    {
        CAPTURE(bad);
        CHECK_FALSE(IsValidMetadataHost(bad));
        const auto endpoint = Resolve(bad, "https", 443);
        CHECK_FALSE(endpoint.ok);
        CHECK(endpoint.error == MetadataEndpointError::BadHost);
    }
    CHECK_FALSE(IsValidMetadataHost(std::string(64, 'a') + ".example"));
    // Four labels of 63: 255 characters, more than a DNS name can have (253).
    const std::string label(63, 'a');
    CHECK_FALSE(IsValidMetadataHost(label + "." + label + "." + label + "." + label));
    CHECK(IsValidMetadataHost(label + "." + label + "." + label + "." + std::string(61, 'b')));
}

TEST_CASE("T10 the host is trimmed and an IPv6 address is bracketed in the URL [data][i173]")
{
    CHECK(Resolve("  play.example.com ", "https", 443).BaseUrl() == "https://play.example.com:443");
    CHECK(Resolve("2001:db8::1", "https", 443).BaseUrl() == "https://[2001:db8::1]:443");
    CHECK(Resolve("[2001:db8::1]", "https", 443).BaseUrl() == "https://[2001:db8::1]:443");
}

TEST_CASE("T11 loopback hosts are localhost, 127.0.0.0/8 and ::1 only [data][i173]")
{
    for (const char* loop : {"localhost", "LOCALHOST", "127.0.0.1", "127.1.2.3", "127.255.255.255", "::1", "[::1]",
                             "0:0:0:0:0:0:0:1"})
    {
        CAPTURE(loop);
        CHECK(IsLoopbackHost(loop));
    }
    for (const char* remote : {"localhost.example.com", "127.0.0.1.example.com", "mylocalhost", "10.0.0.1",
                               "192.168.1.10", "0.0.0.0", "::", "::ffff:127.0.0.1", "126.255.255.255", "128.0.0.1",
                               "play.example.com", "::2", "", "localhost:8080"})
    {
        CAPTURE(remote);
        CHECK_FALSE(IsLoopbackHost(remote));
    }
}

TEST_CASE("T12 WebScheme=http works for a loopback host when written explicitly [data][i173]")
{
    for (const char* loop : {"localhost", "127.0.0.1", "127.0.0.2", "::1", "[::1]"})
    {
        CAPTURE(loop);
        const auto endpoint = Resolve(loop, "http", 8080);
        REQUIRE(endpoint.ok);
        CHECK(endpoint.scheme == WebScheme::Http);
    }
    CHECK(Resolve("::1", "http", 8080).BaseUrl() == "http://[::1]:8080");
    CHECK(Resolve("localhost", "http", 0).BaseUrl() == "http://localhost:8080");
}

TEST_CASE("T13 WebScheme=http to a public or DNS host is refused, never sent [data][i173]")
{
    const std::string remotes[] = {
        "play.example.com", "203.0.113.5", "2001:db8::1", "0.0.0.0",
        std::string("100.") + "128.0.1", std::string("172.") + "32.0.1", std::string("192.") + "169.1.1",
        "localhost.example.com", "::ffff:127.0.0.1",
    };
    for (const std::string& remote : remotes)
    {
        CAPTURE(remote);
        const auto endpoint = Resolve(remote, "http", 80);
        CHECK_FALSE(endpoint.ok);
        CHECK(endpoint.error == MetadataEndpointError::HttpNotLoopback);
        CHECK(endpoint.BaseUrl().empty());
    }
}

TEST_CASE("T13b WebScheme=http to a private home-network IP is accepted [data][i534]")
{
    for (const char* lan : {"10.0.0.1", "172.16.0.1", "172.31.255.254", "192.168.5.26",
                            "169.254.1.10", "100.64.0.1", "100.94.77.60",
                            "fe80::1", "[fe80::1]", "fd00::1", "[fc00::1]"})
    {
        CAPTURE(lan);
        const auto endpoint = Resolve(lan, "http", 18180);
        REQUIRE(endpoint.ok);
        CHECK(endpoint.scheme == WebScheme::Http);
        CHECK(endpoint.port == 18180);
    }
    CHECK(Resolve("192.168.5.26", "http", 18180).BaseUrl() == "http://192.168.5.26:18180");
    CHECK(Resolve("[fe80::1]", "http", 18180).BaseUrl() == "http://[fe80::1]:18180");
}

TEST_CASE("T14 https is the scheme for a loopback host too unless http is written [data][i173]")
{
    const auto endpoint = Resolve("127.0.0.1", "", 8443);
    REQUIRE(endpoint.ok);
    CHECK(endpoint.BaseUrl() == "https://127.0.0.1:8443");
}

TEST_CASE("T15 WebCaFile must name a file [data][i173]")
{
    const auto missing = Resolve("localhost", "https", 8443, "C:/nowhere/dev-ca.pem", &FileMissing);
    CHECK_FALSE(missing.ok);
    CHECK(missing.error == MetadataEndpointError::CaFileMissing);

    const auto there = Resolve("localhost", "https", 8443, " dev-ca.pem ", &FileThere);
    REQUIRE(there.ok);
    CHECK(there.caFile == "dev-ca.pem");

    // The real file check: a file that is not there.
    const auto real = Resolve("localhost", "https", 8443, "i173-no-such-ca-file.pem");
    CHECK(real.error == MetadataEndpointError::CaFileMissing);
}

TEST_CASE("T16 WebCaFile is ignored for loopback http and kept out of the policy [data][i173]")
{
    const auto endpoint = Resolve("localhost", "http", 8080, "dev-ca.pem", &FileMissing);
    REQUIRE(endpoint.ok);
    CHECK(endpoint.caFile.empty());
    CHECK(BuildMetadataTransportPolicy(endpoint, 2500).caFile.empty());
}

TEST_CASE("T17 the transport policy verifies peer and host, refuses redirects, needs TLS 1.2 [data][i173]")
{
    const auto endpoint = Resolve("play.example.com", "https", 443, "ca.pem", &FileThere);
    const auto policy = BuildMetadataTransportPolicy(endpoint, 2500);
    CHECK(policy.allowedProtocol == "https");
    CHECK(policy.verifyPeer);
    CHECK(policy.verifyHost == 2);
    CHECK_FALSE(policy.followRedirects);
    CHECK(policy.maxRedirects == 0);
    CHECK(policy.minTlsVersion == 12);
    CHECK(policy.maxBodyBytes == kMaxMetadataBodyBytes);
    CHECK(policy.caFile == "ca.pem");
    CHECK(policy.revocationBestEffort);
    // The system trust store keeps the TLS backend's own revocation check.
    CHECK_FALSE(BuildMetadataTransportPolicy(Resolve("play.example.com", "https", 443), 2500).revocationBestEffort);
}

TEST_CASE("T18 verification stays on in loopback http mode and with a local CA [data][i173]")
{
    for (const auto& endpoint : {Resolve("127.0.0.1", "http", 8080), Resolve("localhost", "https", 8443, "ca.pem", &FileThere)})
    {
        const auto policy = BuildMetadataTransportPolicy(endpoint, 2500);
        CHECK(policy.verifyPeer);
        CHECK(policy.verifyHost == 2);
        CHECK_FALSE(policy.followRedirects);
    }
    CHECK(BuildMetadataTransportPolicy(Resolve("127.0.0.1", "http", 8080), 2500).allowedProtocol == "http");
}

TEST_CASE("T19 a refused endpoint gets the strictest policy [data][i173]")
{
    const auto refused = Resolve("play.example.com", "http", 80);
    REQUIRE_FALSE(refused.ok);
    const auto policy = BuildMetadataTransportPolicy(refused, 2500);
    CHECK(policy.allowedProtocol == "https");
    CHECK(policy.caFile.empty());
}

TEST_CASE("T20 timeouts are clamped to 250 ms .. 10 s [data][i173]")
{
    const auto endpoint = Resolve("play.example.com", "https", 443);
    CHECK(BuildMetadataTransportPolicy(endpoint, 2500).connectTimeoutMs == 2500);
    CHECK(BuildMetadataTransportPolicy(endpoint, 2500).totalTimeoutMs == 2500);
    CHECK(BuildMetadataTransportPolicy(endpoint, 0).totalTimeoutMs == kMinMetadataTimeoutMs);
    CHECK(BuildMetadataTransportPolicy(endpoint, -5).connectTimeoutMs == kMinMetadataTimeoutMs);
    CHECK(BuildMetadataTransportPolicy(endpoint, 999999).totalTimeoutMs == kMaxMetadataTimeoutMs);
}

TEST_CASE("T21 a refused endpoint requests nothing and the realm stays closed [data][i173]")
{
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    RecordingFetcher fetcher;
    RealmFailureKind kind = RealmFailureKind::None;
    std::string path;
    CHECK_FALSE(RefreshRealmMetadataWithFetcher(Resolve("play.example.com", "http", 80), RealmKey::SeasonNine,
                                                fetcher.Fn(), 0, &kind, &path));
    CHECK(fetcher.urls.empty());
    CHECK(kind == RealmFailureKind::BadConfig);
    CHECK(path == "endpoint");
    CHECK_FALSE(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
    CHECK_FALSE(cache.CanDialGameServer(0));
}

TEST_CASE("T22 an https endpoint asks only https URLs [data][i173]")
{
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    RecordingFetcher fetcher;
    REQUIRE(RefreshRealmMetadataWithFetcher(Resolve("play.example.com", "", 0), RealmKey::SeasonNine, fetcher.Fn()));
    REQUIRE(fetcher.urls.size() == 2);
    CHECK(fetcher.urls[0] == "https://play.example.com:443/data/seasons.json");
    CHECK(fetcher.urls[1] == "https://play.example.com:443/website/data/s9");
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
}

TEST_CASE("T23 a failed https request is not retried, and never over http [data][i173]")
{
    for (const RealmFailureKind failure : {RealmFailureKind::Tls, RealmFailureKind::Network, RealmFailureKind::Timeout,
                                           RealmFailureKind::Redirect, RealmFailureKind::TooLarge,
                                           RealmFailureKind::SchemeRefused})
    {
        auto& cache = RealmSessionCache::Instance();
        cache.ClearAll();
        cache.SwitchRealm(RealmKey::SeasonNine, 44506);
        RecordingFetcher fetcher;
        fetcher.failWith = failure;
        RealmFailureKind kind = RealmFailureKind::None;
        CHECK_FALSE(RefreshRealmMetadataWithFetcher(Resolve("play.example.com", "https", 443), RealmKey::SeasonNine,
                                                    fetcher.Fn(), 0, &kind));
        CHECK(kind == failure);
        REQUIRE(fetcher.urls.size() == 1);
        CHECK(fetcher.urls[0].rfind("https://", 0) == 0);
        CHECK_FALSE(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
    }
}

TEST_CASE("T24 the production fetcher refuses a URL of another scheme before any connection [data][i173]")
{
    const auto https = MakeMetadataFetcher(Resolve("127.0.0.1", "https", 1));
    const auto plain = https("http://127.0.0.1:1/data/seasons.json", 250);
    CHECK_FALSE(plain.ok);
    CHECK(plain.failureKind == RealmFailureKind::SchemeRefused);

    const auto http = MakeMetadataFetcher(Resolve("127.0.0.1", "http", 1));
    const auto secure = http("https://127.0.0.1:1/data/seasons.json", 250);
    CHECK_FALSE(secure.ok);
    CHECK(secure.failureKind == RealmFailureKind::SchemeRefused);

    const auto refused = MakeMetadataFetcher(Resolve("play.example.com", "http", 80));
    CHECK(refused("http://play.example.com:80/data/seasons.json", 250).failureKind == RealmFailureKind::BadConfig);

    // Scheme check is case-insensitive and needs the "://".
    MetadataTransportPolicy policy = BuildMetadataTransportPolicy(Resolve("127.0.0.1", "https", 1), 250);
    CHECK(FetchMetadataJson("httpsx://127.0.0.1:1/", policy).failureKind == RealmFailureKind::SchemeRefused);
    CHECK(FetchMetadataJson("", policy).failureKind == RealmFailureKind::SchemeRefused);
}

TEST_CASE("T25 metadata larger than the limit is refused by the parsers [data][i173]")
{
    std::string big = R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 44506, "arena": null}, "pad": ")";
    big.append(kMaxMetadataBodyBytes, 'x');
    big += "\"}";
    const auto seasons = ParseSeasonsJson(big);
    CHECK_FALSE(seasons.ok);
    CHECK(seasons.errorKind == RealmFailureKind::TooLarge);
    CHECK_FALSE(CanDialRealm(seasons, RealmKey::SeasonSix));

    const auto website = ParseWebsiteDataJson(big);
    CHECK_FALSE(website.ok);
    CHECK(website.errorKind == RealmFailureKind::TooLarge);
}

TEST_CASE("T26 bad realm ports in seasons.json are refused whole [data][i173]")
{
    for (const char* port : {"0", "65536", "-1", "\"44506\"", "44506.5", "true", "[44506]", "{}", "1e3"})
    {
        CAPTURE(port);
        const std::string text =
            std::string(R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": )") + port + R"(, "arena": null}})";
        const auto discovery = ParseSeasonsJson(text);
        CHECK_FALSE(discovery.ok);
        CHECK(discovery.errorKind == RealmFailureKind::BadPort);
        // Not half-used: no realm of this answer can be dialled, the valid S6 port included.
        CHECK_FALSE(CanDialRealm(discovery, RealmKey::SeasonSix));
        CHECK_FALSE(CanDialRealm(discovery, RealmKey::SeasonNine));
    }
}

TEST_CASE("T27 invalid JSON and wrong types are refused [data][i173]")
{
    for (const char* text : {"", "null", "[]", "\"s6\"", "{", "{\"s6\": true", "<html></html>",
                             R"({"s6": "yes", "s9": true, "connect": {"s6": 1, "s9": 2, "arena": null}})",
                             R"({"s6": true, "s9": true, "connect": [44406]})",
                             R"({"s6": true, "s9": true})"})
    {
        CAPTURE(text);
        const auto discovery = ParseSeasonsJson(text);
        CHECK_FALSE(discovery.ok);
        CHECK((discovery.errorKind == RealmFailureKind::BadJson || discovery.errorKind == RealmFailureKind::BadSchema));
    }
    for (const char* text : {"", "[]", R"({"worlds": {}, "servers": []})",
                             R"({"worlds": [{"worldId": 5, "season": "s9", "servers": []}], "servers": []})",
                             R"({"worlds": [], "servers": [{"id": "0"}]})",
                             R"({"worlds": [], "servers": [{"id": 0, "players": -1}]})"})
    {
        CAPTURE(text);
        CHECK_FALSE(ParseWebsiteDataJson(text).ok);
    }
}

TEST_CASE("T28 every refusal has an English and Vietnamese message [data][i173]")
{
    for (const auto error : {MetadataEndpointError::BadScheme, MetadataEndpointError::BadPort,
                             MetadataEndpointError::BadHost, MetadataEndpointError::HttpNotLoopback,
                             MetadataEndpointError::CaFileMissing})
    {
        const std::string text = DescribeMetadataEndpointError(error);
        CHECK(text.find(" / ") != std::string::npos);
    }
    CHECK(DescribeMetadataEndpointError(MetadataEndpointError::None).empty());
    for (const auto kind : {RealmFailureKind::Tls, RealmFailureKind::SchemeRefused, RealmFailureKind::BadConfig,
                            RealmFailureKind::TooLarge, RealmFailureKind::Timeout, RealmFailureKind::Redirect,
                            RealmFailureKind::Network, RealmFailureKind::Http, RealmFailureKind::BadJson})
    {
        CHECK(DescribeMetadataFailure(kind).find(" / ") != std::string::npos);
    }
    CHECK(DescribeMetadataFailure(RealmFailureKind::None).empty());
}

TEST_CASE("T47 LocalWebHttp makes a loopback host http and leaves every other host https [data][i173]")
{
    MetadataEndpointSettings settings;
    settings.localWebHttp = true;
    settings.host = "localhost";
    auto endpoint = ResolveMetadataEndpoint(settings);
    REQUIRE(endpoint.ok);
    CHECK(endpoint.BaseUrl() == "http://localhost:8080");

    settings.host = "127.0.0.1";
    settings.port = 18080;
    CHECK(ResolveMetadataEndpoint(settings).BaseUrl() == "http://127.0.0.1:18080");

    for (const char* remote : {"play.example.com", "203.0.113.5", "2001:db8::1", "localhost.example.com"})
    {
        CAPTURE(remote);
        settings.host = remote;
        settings.port = 0;
        endpoint = ResolveMetadataEndpoint(settings);
        REQUIRE(endpoint.ok);
        CHECK(endpoint.scheme == WebScheme::Https);
        CHECK(endpoint.port == 443);
    }
}

TEST_CASE("T48 an explicit WebScheme wins over LocalWebHttp [data][i173]")
{
    MetadataEndpointSettings settings;
    settings.localWebHttp = true;
    settings.host = "127.0.0.1";
    settings.scheme = "https";
    CHECK(ResolveMetadataEndpoint(settings).BaseUrl() == "https://127.0.0.1:443");

    settings.scheme = "http";
    settings.host = "play.example.com";
    const auto refused = ResolveMetadataEndpoint(settings);
    CHECK_FALSE(refused.ok);
    CHECK(refused.error == MetadataEndpointError::HttpNotLoopback);

    // Off (the default): a loopback host is https like any other.
    MetadataEndpointSettings off;
    off.host = "localhost";
    CHECK(ResolveMetadataEndpoint(off).BaseUrl() == "https://localhost:443");
}

TEST_CASE("T49 WebHost separates HTTPS metadata endpoint from loopback ConnectHost [data][109]")
{
    MetadataEndpointSettings split;
    split.host = "127.0.0.1";
    split.webHost = "play.example.com";
    split.localWebHttp = true; // even with LocalWebHttp=1, remote WebHost stays strictly HTTPS
    const auto resolved = ResolveMetadataEndpoint(split);
    REQUIRE(resolved.ok);
    CHECK(resolved.scheme == WebScheme::Https);
    CHECK(resolved.port == 443);
    CHECK(resolved.urlHost == "play.example.com");
    CHECK(resolved.BaseUrl() == "https://play.example.com:443");

    // Explicit WebScheme=http against remote WebHost is refused even though ConnectHost is 127.0.0.1
    split.scheme = "http";
    const auto refused = ResolveMetadataEndpoint(split);
    CHECK_FALSE(refused.ok);
    CHECK(refused.error == MetadataEndpointError::HttpNotLoopback);

    // Invalid WebHost is refused even if ConnectHost is valid
    split.scheme = "https";
    split.webHost = "not a valid host";
    const auto badWeb = ResolveMetadataEndpoint(split);
    CHECK_FALSE(badWeb.ok);
    CHECK(badWeb.error == MetadataEndpointError::BadHost);
}
