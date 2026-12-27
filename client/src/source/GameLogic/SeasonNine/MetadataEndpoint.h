#pragma once

// Where and how the desktop client reads the host's metadata (`/data/seasons.json`, `/website/data*`), tracker i173.
//
// HTTPS with a verified certificate is the only way to a remote host. Plain HTTP is used only when config.ini asks for
// it explicitly and the host is this computer (localhost, 127.0.0.0/8, ::1): `WebScheme=http`, or `LocalWebHttp=1`
// (http for a loopback host, https for every other host). Nothing here ever falls back from HTTPS to HTTP: a refused
// or failed HTTPS request is an error, never a second plain request.
//
// This file has no network code, so every rule is unit-tested without a server (tests/data/test_metadata_endpoint.cpp).

#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>

class GameConfig;

namespace GameLogic::SeasonNine
{
enum class WebScheme
{
    Https,
    Http,
};

enum class MetadataEndpointError
{
    None,
    /// `WebScheme` is neither `https` nor `http`.
    BadScheme,
    /// `WebPort` is outside 1..65535 (0 / missing means the scheme's default).
    BadPort,
    /// The host is empty or not a valid DNS name, IPv4 address or IPv6 address.
    BadHost,
    /// `WebScheme=http` for a host that is not this computer.
    HttpNotLoopback,
    /// `WebCaFile` is set but names no readable file.
    CaFileMissing,
};

/// The metadata settings as config.ini (and the command line's host) give them, not yet checked.
struct MetadataEndpointSettings
{
    /// The connect server's host: config.ini `ServerIP`, or the command line's `/u`.
    std::string host;
    /// Optional separate HTTPS/HTTP metadata host (`WebHost` / `HNMO_WEB_HOST`); falls back to `host` when empty.
    std::string webHost;
    /// config.ini `WebScheme`: `https` (the default when empty) or `http`.
    std::string scheme;
    /// config.ini `LocalWebHttp=1`: when `scheme` is empty, a loopback host is read over http (the bridge's own port);
    /// any other host stays https. It never makes a remote request plain.
    bool localWebHttp = false;
    /// config.ini `WebPort`: 0 when missing (then 443 for https, 8080 for http).
    int port = 0;
    /// config.ini `WebCaFile`: an optional PEM CA bundle that replaces the system trust store for metadata requests.
    std::string caFile;
};

/// A checked metadata endpoint. Only `ok` endpoints are ever requested.
struct MetadataEndpoint
{
    bool ok = false;
    MetadataEndpointError error = MetadataEndpointError::None;
    WebScheme scheme = WebScheme::Https;
    /// The host as written in a URL: an IPv6 address is in brackets.
    std::string urlHost;
    uint16_t port = 0;
    std::string caFile;

    /// `https://host:port` (or `http://` in loopback dev mode); empty when not `ok`.
    std::string BaseUrl() const;
};

/// The libcurl settings of one metadata request, as data, so tests can check them without a request.
struct MetadataTransportPolicy
{
    /// The only protocol libcurl may use for this request ("https", or "http" in loopback dev mode).
    std::string allowedProtocol;
    bool verifyPeer = true;
    /// CURLOPT_SSL_VERIFYHOST: 2 checks the certificate's name.
    long verifyHost = 2;
    bool followRedirects = false;
    long maxRedirects = 0;
    /// The lowest TLS version accepted: 12 means TLS 1.2.
    int minTlsVersion = 12;
    long connectTimeoutMs = 0;
    long totalTimeoutMs = 0;
    size_t maxBodyBytes = 0;
    /// CURLOPT_CAINFO when not empty.
    std::string caFile;
    /// CURLSSLOPT_REVOKE_BEST_EFFORT, only with `caFile`: a private CA has no revocation service, and Windows'
    /// Schannel would refuse its certificates as "revocation status unknown". A certificate whose revocation status
    /// is known to be revoked is still refused; chain and name checks are unchanged. Other TLS backends ignore it.
    bool revocationBestEffort = false;
};

inline constexpr uint16_t kDefaultHttpsMetadataPort = 443;
/// The bridge's own web port, for loopback dev mode.
inline constexpr uint16_t kDefaultHttpMetadataPort = 8080;
/// The largest metadata document accepted. `/website/data` is a few kilobytes; anything near this is not metadata.
inline constexpr size_t kMaxMetadataBodyBytes = 1024 * 1024;
/// Connection and total timeouts are clamped to this range.
inline constexpr long kMinMetadataTimeoutMs = 250;
inline constexpr long kMaxMetadataTimeoutMs = 10000;

/// `https` or `http` in any case, surrounding blanks ignored; empty is `https`. Anything else is refused.
bool ParseWebScheme(std::string_view text, WebScheme& out);

/// A DNS name (letters, digits, '-', dots; labels of 1..63, at most 253 in all, not ending in a numeric label), a
/// dotted-quad IPv4 address without leading zeros, or an IPv6 address (bare or in brackets, no zone).
bool IsValidMetadataHost(std::string_view host);

/// `localhost` (any case), an IPv4 address in 127.0.0.0/8, or the IPv6 loopback `::1` (bare or in brackets).
bool IsLoopbackHost(std::string_view host);

/// Checks every setting; the result is `ok` only when all of them are valid. `fileExists` is the CA file check (a seam
/// for tests); nullptr uses the real file system.
MetadataEndpoint ResolveMetadataEndpoint(const MetadataEndpointSettings& settings,
                                         bool (*fileExists)(const std::string& path) = nullptr);

/// Builds metadata settings from `config` (honouring `WebHost` and `HNMO_WEB_*` overrides) with `serverHost`
/// (`ServerIP` / `/u`) as fallback when `WebHost` is empty.
MetadataEndpointSettings BuildMetadataEndpointSettings(std::wstring_view serverHost, const GameConfig& config);

/// The transport rules of a request to `endpoint` that may take `timeoutMs`.
MetadataTransportPolicy BuildMetadataTransportPolicy(const MetadataEndpoint& endpoint, long timeoutMs);

/// One line that tells a player or host what is wrong and what to change, in English and Vietnamese.
std::string DescribeMetadataEndpointError(MetadataEndpointError error);

} // namespace GameLogic::SeasonNine
