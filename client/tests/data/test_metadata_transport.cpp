// Tracker i173: real metadata requests through libcurl against servers this test runs on 127.0.0.1 (an ephemeral
// port each). A plain HTTP server stands in for the bridge; an OpenSSL TLS server, with a certificate authority and
// certificates made in memory when the case runs (no key is stored anywhere), stands in for a reverse proxy.
//
// Nothing here reaches another machine. When this computer refuses loopback connections (a VPN's filter, say) the
// cases print MU_TEST_SKIPPED and CTest reports them skipped, not passed.
//
// Each case name starts with its row in the i173 test matrix (T01..T48).

#include "stdafx.h"

#include "doctest.h"

#include "Core/Platform/WinSock.h"
#include "GameLogic/SeasonNine/MetadataEndpoint.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"

#include <curl/curl.h>
#include <openssl/err.h>
#include <openssl/evp.h>
#include <openssl/pem.h>
#include <openssl/ssl.h>
#include <openssl/x509.h>
#include <openssl/x509v3.h>

#include <atomic>
#include <chrono>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#ifndef _WIN32
#include <csignal>
#include <sys/time.h>
#endif

using namespace GameLogic::SeasonNine;

namespace
{
constexpr const char* kSeasons = R"({"s6": true, "s9": true, "connect": {"s6": 44406, "s9": 44506, "arena": null}})";
constexpr const char* kWebsiteS9 = R"({"worlds": [{"worldId": "s9-1", "season": "s9", "servers": [{"id": 0}]}],
                                      "servers": [{"id": 0}]})";

std::string HttpResponse(int status, const std::string& body, const std::string& extraHeaders = "")
{
    const char* reason = status == 200 ? "OK" : status == 302 ? "Found" : status == 500 ? "Internal Server Error" : "X";
    return "HTTP/1.1 " + std::to_string(status) + " " + reason + "\r\nContent-Type: application/json\r\nContent-Length: "
           + std::to_string(body.size()) + "\r\nConnection: close\r\n" + extraHeaders + "\r\n" + body;
}

void SetReceiveTimeout(SOCKET s, int ms)
{
#ifdef _WIN32
    const DWORD value = static_cast<DWORD>(ms);
    setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, reinterpret_cast<const char*>(&value), sizeof(value));
#else
    timeval tv{ms / 1000, (ms % 1000) * 1000};
    setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, &tv, sizeof(tv));
#endif
}

void SendAll(SOCKET s, const std::string& data)
{
    size_t sent = 0;
    while (sent < data.size())
    {
        const int n = ::send(s, data.data() + sent, static_cast<int>((std::min<size_t>)(data.size() - sent, 64 * 1024)), 0);
        if (n <= 0)
        {
            return;
        }
        sent += static_cast<size_t>(n);
    }
}

using CtxPtr = std::unique_ptr<SSL_CTX, decltype(&SSL_CTX_free)>;

/// A one-thread server on 127.0.0.1: plain (answers whatever it receives) or TLS (answers after the handshake).
class LoopbackServer
{
public:
    enum class Mode
    {
        Plain,
        Tls,
        /// Accepts and never answers.
        Hang,
    };

    LoopbackServer(Mode mode, std::string response, SSL_CTX* tls = nullptr)
        : m_mode(mode), m_response(std::move(response)), m_tls(tls)
    {
#ifndef _WIN32
        // The game's client refuses some answers half way (too large, wrong certificate) and closes; the test server's
        // next write then raises SIGPIPE, which on macOS ends the test process. Writes get an error return instead.
        static const bool ignoreBrokenPipe = (std::signal(SIGPIPE, SIG_IGN), true);
        (void)ignoreBrokenPipe;
#endif
        WSADATA data{};
        WSAStartup(MAKEWORD(2, 2), &data);
        m_listen = ::socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        if (m_listen == INVALID_SOCKET)
        {
            return;
        }
        sockaddr_in addr{};
        addr.sin_family = AF_INET;
        addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        addr.sin_port = 0;
        if (::bind(m_listen, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) != 0 || ::listen(m_listen, 8) != 0)
        {
            return;
        }
        socklen_t len = sizeof(addr);
        if (::getsockname(m_listen, reinterpret_cast<sockaddr*>(&addr), &len) != 0)
        {
            return;
        }
        m_port = ntohs(addr.sin_port);
        m_thread = std::thread([this] { Run(); });
    }

    ~LoopbackServer()
    {
        m_stop = true;
        if (m_thread.joinable())
        {
            m_thread.join();
        }
        if (m_listen != INVALID_SOCKET)
        {
            closesocket(m_listen);
        }
    }

    uint16_t Port() const { return m_port; }
    int Connections() const { return m_connections; }
    /// Requests that arrived as plain HTTP text ("GET ...").
    int PlainRequests() const { return m_plainRequests; }
    /// Connections whose first bytes were a TLS ClientHello.
    int TlsHellos() const { return m_tlsHellos; }
    std::vector<std::string> RequestLines() const
    {
        std::lock_guard lock(m_mutex);
        return m_requestLines;
    }

private:
    void Run()
    {
        while (!m_stop)
        {
            fd_set set;
            FD_ZERO(&set);
            FD_SET(m_listen, &set);
            timeval tv{0, 20000};
            if (::select(static_cast<int>(m_listen + 1), &set, nullptr, nullptr, &tv) <= 0)
            {
                continue;
            }
            const SOCKET client = ::accept(m_listen, nullptr, nullptr);
            if (client == INVALID_SOCKET)
            {
                continue;
            }
            ++m_connections;
            SetReceiveTimeout(client, 3000);
            switch (m_mode)
            {
            case Mode::Hang:
                while (!m_stop)
                {
                    std::this_thread::sleep_for(std::chrono::milliseconds(10));
                }
                break;
            case Mode::Plain:
                ServePlain(client);
                break;
            case Mode::Tls:
                ServeTls(client);
                break;
            }
            // Half-close, then wait for the client to close first: on some PCs a server's plain close reaches the
            // client as a reset (hnmo-reference NOTES.md, "Loopback on this PC"), which would turn a good answer
            // into a network error.
            ::shutdown(client, 1 /* SD_SEND / SHUT_WR */);
            char drain[512];
            while (::recv(client, drain, sizeof(drain), 0) > 0)
            {
            }
            closesocket(client);
        }
    }

    void Record(const std::string& request)
    {
        if (request.rfind("GET ", 0) == 0)
        {
            ++m_plainRequests;
            std::lock_guard lock(m_mutex);
            m_requestLines.push_back(request.substr(0, request.find("\r\n")));
        }
    }

    void ServePlain(SOCKET client)
    {
        std::string request;
        char buffer[4096];
        while (request.find("\r\n\r\n") == std::string::npos)
        {
            const int n = ::recv(client, buffer, sizeof(buffer), 0);
            if (n <= 0)
            {
                break;
            }
            request.append(buffer, static_cast<size_t>(n));
            if (static_cast<unsigned char>(request[0]) == 0x16)
            {
                ++m_tlsHellos; // a TLS ClientHello: answer plain HTTP, as a plain server would
                break;
            }
        }
        Record(request);
        SendAll(client, m_response);
    }

    void ServeTls(SOCKET client)
    {
        SSL* ssl = SSL_new(m_tls);
        SSL_set_fd(ssl, static_cast<int>(client));
        if (SSL_accept(ssl) == 1)
        {
            std::string request;
            char buffer[4096];
            while (request.find("\r\n\r\n") == std::string::npos)
            {
                const int n = SSL_read(ssl, buffer, sizeof(buffer));
                if (n <= 0)
                {
                    break;
                }
                request.append(buffer, static_cast<size_t>(n));
            }
            Record(request);
            size_t sent = 0;
            while (sent < m_response.size())
            {
                const int n = SSL_write(ssl, m_response.data() + sent,
                                        static_cast<int>((std::min<size_t>)(m_response.size() - sent, 16 * 1024)));
                if (n <= 0)
                {
                    break;
                }
                sent += static_cast<size_t>(n);
            }
            SSL_shutdown(ssl);
        }
        else
        {
            ++m_tlsHandshakeFailures;
        }
        SSL_free(ssl);
    }

    Mode m_mode;
    std::string m_response;
    SSL_CTX* m_tls;
    SOCKET m_listen = INVALID_SOCKET;
    uint16_t m_port = 0;
    std::thread m_thread;
    std::atomic_bool m_stop{false};
    std::atomic_int m_connections{0};
    std::atomic_int m_plainRequests{0};
    std::atomic_int m_tlsHellos{0};
    std::atomic_int m_tlsHandshakeFailures{0};
    mutable std::mutex m_mutex;
    std::vector<std::string> m_requestLines;
};

// --- Test certificates, made in memory each run --------------------------------------------------------------------

using KeyPtr = std::unique_ptr<EVP_PKEY, decltype(&EVP_PKEY_free)>;
using CertPtr = std::unique_ptr<X509, decltype(&X509_free)>;

KeyPtr MakeKey()
{
    EVP_PKEY_CTX* ctx = EVP_PKEY_CTX_new_id(EVP_PKEY_EC, nullptr);
    EVP_PKEY* key = nullptr;
    if (ctx != nullptr && EVP_PKEY_keygen_init(ctx) == 1
        && EVP_PKEY_CTX_set_ec_paramgen_curve_nid(ctx, NID_X9_62_prime256v1) == 1)
    {
        EVP_PKEY_keygen(ctx, &key);
    }
    EVP_PKEY_CTX_free(ctx);
    return KeyPtr(key, &EVP_PKEY_free);
}

void AddExtension(X509* cert, X509* issuer, int nid, const char* value)
{
    X509V3_CTX ctx;
    X509V3_set_ctx_nodb(&ctx);
    X509V3_set_ctx(&ctx, issuer, cert, nullptr, nullptr, 0);
    X509_EXTENSION* ext = X509V3_EXT_conf_nid(nullptr, &ctx, nid, value);
    if (ext != nullptr)
    {
        X509_add_ext(cert, ext, -1);
        X509_EXTENSION_free(ext);
    }
}

/// A CA (issuer == nullptr) or a server certificate signed by `issuer`. `validFromDays`/`validToDays` are relative.
CertPtr MakeCert(EVP_PKEY* key, EVP_PKEY* issuerKey, X509* issuer, const char* commonName, const char* subjectAltName,
                 long validFromDays, long validToDays)
{
    static long serial = 1000;
    X509* cert = X509_new();
    X509_set_version(cert, 2);
    ASN1_INTEGER_set(X509_get_serialNumber(cert), ++serial);
    X509_gmtime_adj(X509_getm_notBefore(cert), validFromDays * 86400L);
    X509_gmtime_adj(X509_getm_notAfter(cert), validToDays * 86400L);
    X509_set_pubkey(cert, key);
    // A name of our own: newer OpenSSL (3.6+, macOS arm64 runners) returns the subject name as const.
    X509_NAME* name = X509_NAME_new();
    X509_NAME_add_entry_by_txt(name, "CN", MBSTRING_ASC, reinterpret_cast<const unsigned char*>(commonName), -1, -1, 0);
    X509_set_subject_name(cert, name);
    X509_set_issuer_name(cert, issuer != nullptr ? X509_get_subject_name(issuer) : name);
    X509_NAME_free(name);
    X509* signer = issuer != nullptr ? issuer : cert;
    AddExtension(cert, signer, NID_subject_key_identifier, "hash");
    if (issuer == nullptr)
    {
        AddExtension(cert, signer, NID_basic_constraints, "critical,CA:TRUE");
        AddExtension(cert, signer, NID_key_usage, "critical,keyCertSign,cRLSign");
    }
    else
    {
        AddExtension(cert, signer, NID_authority_key_identifier, "keyid:always");
        AddExtension(cert, signer, NID_basic_constraints, "critical,CA:FALSE");
        AddExtension(cert, signer, NID_key_usage, "critical,digitalSignature");
        AddExtension(cert, signer, NID_ext_key_usage, "serverAuth");
        AddExtension(cert, signer, NID_subject_alt_name, subjectAltName);
    }
    X509_sign(cert, issuerKey, EVP_sha256());
    return CertPtr(cert, &X509_free);
}

struct TestPki
{
    KeyPtr caKey{nullptr, &EVP_PKEY_free};
    CertPtr ca{nullptr, &X509_free};
    KeyPtr serverKey{nullptr, &EVP_PKEY_free};
    std::filesystem::path caFile;

    TestPki()
    {
        caKey = MakeKey();
        serverKey = MakeKey();
        if (!caKey || !serverKey)
        {
            return;
        }
        ca = MakeCert(caKey.get(), caKey.get(), nullptr, "HNMO i173 test CA (made at run time)", nullptr, -1, 1);
        caFile = std::filesystem::temp_directory_path() / ("hnmo-i173-test-ca-" + std::to_string(GetCurrentProcessIdPortable()) + ".pem");
        // Through a memory BIO: a FILE* handed to OpenSSL's DLL needs OpenSSL's applink on Windows.
        BIO* bio = BIO_new(BIO_s_mem());
        PEM_write_bio_X509(bio, ca.get()); // the public CA certificate only; its key never leaves memory
        char* pem = nullptr;
        const long length = BIO_get_mem_data(bio, &pem);
        std::ofstream(caFile, std::ios::binary).write(pem, length);
        BIO_free(bio);
    }

    ~TestPki()
    {
        std::error_code ec;
        std::filesystem::remove(caFile, ec);
    }

    static unsigned long GetCurrentProcessIdPortable();

    CtxPtr ServerContext(const char* subjectAltName, long validFromDays = -1, long validToDays = 1,
                         int maxTlsVersion = 0) const
    {
        CtxPtr ctx(SSL_CTX_new(TLS_server_method()), &SSL_CTX_free);
        const auto leaf = MakeCert(serverKey.get(), caKey.get(), ca.get(), "metadata test server", subjectAltName,
                                   validFromDays, validToDays);
        SSL_CTX_use_certificate(ctx.get(), leaf.get());
        SSL_CTX_use_PrivateKey(ctx.get(), serverKey.get());
        if (maxTlsVersion != 0)
        {
            SSL_CTX_set_security_level(ctx.get(), 0);
            SSL_CTX_set_cipher_list(ctx.get(), "DEFAULT:@SECLEVEL=0");
            SSL_CTX_set_min_proto_version(ctx.get(), TLS1_VERSION);
            SSL_CTX_set_max_proto_version(ctx.get(), maxTlsVersion);
        }
        return ctx;
    }
};

unsigned long TestPki::GetCurrentProcessIdPortable()
{
#ifdef _WIN32
    return ::GetCurrentProcessId();
#else
    return static_cast<unsigned long>(::getpid());
#endif
}

const TestPki& Pki()
{
    static const TestPki pki;
    return pki;
}

MetadataEndpoint Endpoint(const std::string& host, const std::string& scheme, uint16_t port, const std::string& ca = "")
{
    MetadataEndpointSettings settings;
    settings.host = host;
    settings.scheme = scheme;
    settings.port = port;
    settings.caFile = ca;
    return ResolveMetadataEndpoint(settings);
}

HttpFetchResult Fetch(const MetadataEndpoint& endpoint, const std::string& path, long timeoutMs = 3000)
{
    return MakeMetadataFetcher(endpoint)(endpoint.BaseUrl() + path, timeoutMs);
}

/// True when a plain request to our own loopback server comes back; otherwise the case is skipped (see the top).
bool LoopbackWorks()
{
    static const bool works = [] {
        LoopbackServer server(LoopbackServer::Mode::Plain, HttpResponse(200, kSeasons));
        if (server.Port() == 0)
        {
            return false;
        }
        const auto result = Fetch(Endpoint("127.0.0.1", "http", server.Port()), "/data/seasons.json");
        return result.ok && result.body == kSeasons;
    }();
    return works;
}

#define REQUIRE_LOOPBACK()                                                                                           \
    if (!LoopbackWorks())                                                                                            \
    {                                                                                                                \
        MESSAGE("MU_TEST_SKIPPED: this computer refuses loopback HTTP connections (a VPN filter?)");                 \
        return;                                                                                                      \
    }

bool TlsTestsPossible()
{
    return Pki().ca != nullptr && !Pki().caFile.empty() && std::filesystem::exists(Pki().caFile);
}

#define REQUIRE_TLS_PKI()                                                                                            \
    REQUIRE_LOOPBACK();                                                                                              \
    if (!TlsTestsPossible())                                                                                         \
    {                                                                                                                \
        MESSAGE("MU_TEST_SKIPPED: the test certificates could not be made");                                         \
        return;                                                                                                      \
    }
} // namespace

TEST_CASE("T29 loopback dev mode reads metadata over explicit http [data][i173][live]")
{
    REQUIRE_LOOPBACK();
    LoopbackServer server(LoopbackServer::Mode::Plain, HttpResponse(200, kSeasons));
    const auto result = Fetch(Endpoint("127.0.0.1", "http", server.Port()), "/data/seasons.json");
    CHECK(result.ok);
    CHECK(result.httpStatus == 200);
    CHECK(ParseSeasonsJson(result.body).ok);
    CHECK(server.PlainRequests() == 1);
    CHECK(server.RequestLines().at(0) == "GET /data/seasons.json HTTP/1.1");
}

TEST_CASE("T30 a redirect is refused and not followed [data][i173][live]")
{
    REQUIRE_LOOPBACK();
    LoopbackServer target(LoopbackServer::Mode::Plain, HttpResponse(200, kSeasons));
    LoopbackServer server(LoopbackServer::Mode::Plain,
                          HttpResponse(302, "", "Location: http://127.0.0.1:" + std::to_string(target.Port())
                                                    + "/data/seasons.json\r\n"));
    const auto result = Fetch(Endpoint("127.0.0.1", "http", server.Port()), "/data/seasons.json");
    CHECK_FALSE(result.ok);
    CHECK(result.failureKind == RealmFailureKind::Redirect);
    CHECK(result.body.empty());
    CHECK(server.Connections() == 1);
    CHECK(target.Connections() == 0);
}

TEST_CASE("T31 a response over the size limit is refused, Content-Length or not [data][i173][live]")
{
    REQUIRE_LOOPBACK();
    const std::string big(kMaxMetadataBodyBytes + 1, ' ');
    {
        LoopbackServer server(LoopbackServer::Mode::Plain, HttpResponse(200, big));
        const auto result = Fetch(Endpoint("127.0.0.1", "http", server.Port()), "/website/data");
        CHECK_FALSE(result.ok);
        CHECK(result.failureKind == RealmFailureKind::TooLarge);
        CHECK(result.body.empty());
    }
    {
        // No Content-Length: the body ends when the connection closes, and the limit stops it on the way.
        LoopbackServer server(LoopbackServer::Mode::Plain,
                              "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\n\r\n" + big);
        const auto result = Fetch(Endpoint("127.0.0.1", "http", server.Port()), "/website/data");
        CHECK_FALSE(result.ok);
        CHECK(result.failureKind == RealmFailureKind::TooLarge);
        CHECK(result.body.empty());
    }
    {
        const std::string atLimit(kMaxMetadataBodyBytes, ' ');
        LoopbackServer server(LoopbackServer::Mode::Plain, HttpResponse(200, atLimit));
        CHECK(Fetch(Endpoint("127.0.0.1", "http", server.Port()), "/website/data").ok);
    }
}

TEST_CASE("T32 a server that never answers times out [data][i173][live]")
{
    REQUIRE_LOOPBACK();
    LoopbackServer server(LoopbackServer::Mode::Hang, "");
    const auto started = std::chrono::steady_clock::now();
    const auto result = Fetch(Endpoint("127.0.0.1", "http", server.Port()), "/data/seasons.json", 300);
    const auto took = std::chrono::steady_clock::now() - started;
    CHECK_FALSE(result.ok);
    CHECK(result.failureKind == RealmFailureKind::Timeout);
    CHECK(took < std::chrono::seconds(3));
}

TEST_CASE("T33 an HTTP error status is a failure [data][i173][live]")
{
    REQUIRE_LOOPBACK();
    LoopbackServer server(LoopbackServer::Mode::Plain, HttpResponse(500, kSeasons));
    const auto result = Fetch(Endpoint("127.0.0.1", "http", server.Port()), "/data/seasons.json");
    CHECK_FALSE(result.ok);
    CHECK(result.failureKind == RealmFailureKind::Http);
    CHECK(result.httpStatus == 500);
    CHECK(result.body.empty());
}

TEST_CASE("T34 https to a plain HTTP server fails once and sends nothing in plain text [data][i173][live]")
{
    REQUIRE_LOOPBACK();
    LoopbackServer server(LoopbackServer::Mode::Plain, HttpResponse(200, kSeasons));
    const auto result = Fetch(Endpoint("127.0.0.1", "https", server.Port()), "/data/seasons.json");
    CHECK_FALSE(result.ok);
    CHECK((result.failureKind == RealmFailureKind::Tls || result.failureKind == RealmFailureKind::Network));
    CHECK(server.Connections() == 1);
    CHECK(server.TlsHellos() == 1);
    CHECK(server.PlainRequests() == 0); // no fallback: the request never went out as plain HTTP
}

TEST_CASE("T35 a realm refresh over https to a plain server never falls back to http [data][i173][live]")
{
    REQUIRE_LOOPBACK();
    LoopbackServer server(LoopbackServer::Mode::Plain, HttpResponse(200, kSeasons));
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    RealmFailureKind kind = RealmFailureKind::None;
    CHECK_FALSE(RefreshRealmMetadata(Endpoint("127.0.0.1", "https", server.Port()), RealmKey::SeasonNine, &kind));
    CHECK((kind == RealmFailureKind::Tls || kind == RealmFailureKind::Network));
    CHECK(server.Connections() == 1);
    CHECK(server.PlainRequests() == 0);
    CHECK_FALSE(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
}

TEST_CASE("T36 WebScheme=http to a remote host opens no connection [data][i173][live]")
{
    REQUIRE_LOOPBACK();
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    // 192.0.2.1 (TEST-NET-1) is never routed; the refusal comes before any attempt, so the case is instant.
    const auto endpoint = Endpoint("192.0.2.1", "http", 8080);
    REQUIRE_FALSE(endpoint.ok);
    RealmFailureKind kind = RealmFailureKind::None;
    const auto started = std::chrono::steady_clock::now();
    CHECK_FALSE(RefreshRealmMetadata(endpoint, RealmKey::SeasonNine, &kind));
    CHECK(kind == RealmFailureKind::BadConfig);
    CHECK(std::chrono::steady_clock::now() - started < std::chrono::milliseconds(200));
}

TEST_CASE("T37 a certificate from an unknown authority is refused with verification on [data][i173][live]")
{
    REQUIRE_TLS_PKI();
    const auto ctx = Pki().ServerContext("IP:127.0.0.1,DNS:localhost");
    LoopbackServer server(LoopbackServer::Mode::Tls, HttpResponse(200, kSeasons), ctx.get());
    const auto result = Fetch(Endpoint("127.0.0.1", "https", server.Port()), "/data/seasons.json");
    CHECK_FALSE(result.ok);
    CHECK(result.failureKind == RealmFailureKind::Tls);
    CHECK(server.PlainRequests() == 0);
    CHECK(server.Connections() == 1);
}

TEST_CASE("T38 WebCaFile trusts a local CA and the refresh succeeds over https [data][i173][live]")
{
    REQUIRE_TLS_PKI();
    const auto ctx = Pki().ServerContext("IP:127.0.0.1,DNS:localhost");
    LoopbackServer server(LoopbackServer::Mode::Tls, HttpResponse(200, kSeasons), ctx.get());
    const auto endpoint = Endpoint("127.0.0.1", "https", server.Port(), Pki().caFile.string());
    REQUIRE(endpoint.ok);
    const auto result = Fetch(endpoint, "/data/seasons.json");
    CHECK_MESSAGE(result.ok, "failure kind " << static_cast<int>(result.failureKind) << ": " << result.detail);
    CHECK(ParseSeasonsJson(result.body).ok);
    CHECK(server.PlainRequests() == 1); // one request, inside TLS
}

TEST_CASE("T39 WebCaFile with the host name localhost [data][i173][live]")
{
    REQUIRE_TLS_PKI();
    const auto ctx = Pki().ServerContext("IP:127.0.0.1,DNS:localhost");
    LoopbackServer server(LoopbackServer::Mode::Tls, HttpResponse(200, kWebsiteS9), ctx.get());
    // localhost can resolve to ::1 first; the server listens on 127.0.0.1, which libcurl tries next.
    const auto result = Fetch(Endpoint("localhost", "https", server.Port(), Pki().caFile.string()), "/website/data/s9");
    CHECK_MESSAGE(result.ok, "failure kind " << static_cast<int>(result.failureKind) << ": " << result.detail);
    CHECK(ParseWebsiteDataJson(result.body).ok);
}

TEST_CASE("T40 a trusted certificate for another name is refused [data][i173][live]")
{
    REQUIRE_TLS_PKI();
    const auto ctx = Pki().ServerContext("DNS:other.example");
    LoopbackServer server(LoopbackServer::Mode::Tls, HttpResponse(200, kSeasons), ctx.get());
    const auto result = Fetch(Endpoint("127.0.0.1", "https", server.Port(), Pki().caFile.string()), "/data/seasons.json");
    CHECK_FALSE(result.ok);
    CHECK(result.failureKind == RealmFailureKind::Tls);
    CHECK(server.PlainRequests() == 0);
}

TEST_CASE("T41 an expired certificate is refused [data][i173][live]")
{
    REQUIRE_TLS_PKI();
    const auto ctx = Pki().ServerContext("IP:127.0.0.1,DNS:localhost", -3, -1);
    LoopbackServer server(LoopbackServer::Mode::Tls, HttpResponse(200, kSeasons), ctx.get());
    const auto result = Fetch(Endpoint("127.0.0.1", "https", server.Port(), Pki().caFile.string()), "/data/seasons.json");
    CHECK_FALSE(result.ok);
    CHECK(result.failureKind == RealmFailureKind::Tls);
    CHECK(server.PlainRequests() == 0);
}

TEST_CASE("T42 a server that offers only TLS 1.1 is refused [data][i173][live]")
{
    REQUIRE_TLS_PKI();
    const auto ctx = Pki().ServerContext("IP:127.0.0.1,DNS:localhost", -1, 1, TLS1_1_VERSION);
    LoopbackServer server(LoopbackServer::Mode::Tls, HttpResponse(200, kSeasons), ctx.get());
    const auto result = Fetch(Endpoint("127.0.0.1", "https", server.Port(), Pki().caFile.string()), "/data/seasons.json");
    CHECK_FALSE(result.ok);
    CHECK((result.failureKind == RealmFailureKind::Tls || result.failureKind == RealmFailureKind::Network));
    CHECK(server.PlainRequests() == 0);
}

TEST_CASE("T43 a server that offers at most TLS 1.2 is accepted [data][i173][live]")
{
    REQUIRE_TLS_PKI();
    const auto ctx = Pki().ServerContext("IP:127.0.0.1,DNS:localhost", -1, 1, TLS1_2_VERSION);
    LoopbackServer server(LoopbackServer::Mode::Tls, HttpResponse(200, kSeasons), ctx.get());
    const auto result = Fetch(Endpoint("127.0.0.1", "https", server.Port(), Pki().caFile.string()), "/data/seasons.json");
    CHECK_MESSAGE(result.ok, "failure kind " << static_cast<int>(result.failureKind) << ": " << result.detail);
}

TEST_CASE("T44 a redirect over https is refused and not followed [data][i173][live]")
{
    REQUIRE_TLS_PKI();
    LoopbackServer target(LoopbackServer::Mode::Plain, HttpResponse(200, kSeasons));
    const auto ctx = Pki().ServerContext("IP:127.0.0.1,DNS:localhost");
    LoopbackServer server(LoopbackServer::Mode::Tls,
                          HttpResponse(301, "", "Location: http://127.0.0.1:" + std::to_string(target.Port())
                                                    + "/data/seasons.json\r\n"),
                          ctx.get());
    const auto result = Fetch(Endpoint("127.0.0.1", "https", server.Port(), Pki().caFile.string()), "/data/seasons.json");
    CHECK_FALSE(result.ok);
    CHECK(result.failureKind == RealmFailureKind::Redirect);
    CHECK(target.Connections() == 0);
}

TEST_CASE("T45 a full realm refresh over https with a local CA [data][i173][live]")
{
    REQUIRE_TLS_PKI();
    // One server answers both paths: seasons.json first, then the Season 9 website data.
    const auto ctx = Pki().ServerContext("IP:127.0.0.1,DNS:localhost");
    LoopbackServer seasons(LoopbackServer::Mode::Tls, HttpResponse(200, kSeasons), ctx.get());
    LoopbackServer website(LoopbackServer::Mode::Tls, HttpResponse(200, kWebsiteS9), ctx.get());
    const auto seasonsEndpoint = Endpoint("127.0.0.1", "https", seasons.Port(), Pki().caFile.string());
    const auto websiteEndpoint = Endpoint("127.0.0.1", "https", website.Port(), Pki().caFile.string());
    auto& cache = RealmSessionCache::Instance();
    cache.ClearAll();
    cache.SwitchRealm(RealmKey::SeasonNine, 44506);
    // The production fetcher of the seasons endpoint, sent to the website server for the second path.
    const auto fetch = MakeMetadataFetcher(seasonsEndpoint);
    const HttpGetFn routed = [&](const std::string& url, long timeoutMs) {
        if (url.find("/website/") != std::string::npos)
        {
            return MakeMetadataFetcher(websiteEndpoint)(websiteEndpoint.BaseUrl() + "/website/data/s9", timeoutMs);
        }
        return fetch(url, timeoutMs);
    };
    RealmFailureKind kind = RealmFailureKind::None;
    CHECK(RefreshRealmMetadataWithFetcher(seasonsEndpoint, RealmKey::SeasonNine, routed, 0, &kind));
    CHECK(kind == RealmFailureKind::None);
    CHECK(cache.CanDialConnectEndpoint(RealmKey::SeasonNine));
    CHECK(seasons.PlainRequests() == 1);
    CHECK(website.PlainRequests() == 1);
}

TEST_CASE("T46 this libcurl supports what the policy needs [data][i173][live]")
{
    const curl_version_info_data* info = curl_version_info(CURLVERSION_NOW);
    REQUIRE(info != nullptr);
    MESSAGE("libcurl " << std::string(info->version) << ", TLS "
                       << std::string(info->ssl_version != nullptr ? info->ssl_version : "none"));
    CHECK((info->features & CURL_VERSION_SSL) != 0);
    bool https = false;
    for (const char* const* p = info->protocols; p != nullptr && *p != nullptr; ++p)
    {
        https = https || std::string(*p) == "https";
    }
    CHECK(https);
}
