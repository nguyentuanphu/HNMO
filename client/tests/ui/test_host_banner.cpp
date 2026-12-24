// doctest unit tests for the host's cash shop banner: what its website may answer, the request on its own thread, and
// the picture's way into a document.

#include <doctest.h>

#include <RmlUi/Core.h>

#include <atomic>
#include <chrono>
#include <condition_variable>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <mutex>
#include <string>
#include <thread>
#include <utility>
#include <vector>

#include "GameShop/HostBanner.h"
#include "GameShop/HostBannerRequest.h"
#include "UI/RmlBridge/RmlMemoryImage.h"

using namespace std::chrono_literals;
using GameLogic::SeasonNine::HttpFetchResult;
using GameLogic::SeasonNine::HttpGetFn;
using GameShop::HostBanner;
using GameShop::HostBannerAnswer;
using GameShop::HostBannerRequest;
using Kind = GameShop::HostBannerAnswer::Kind;

namespace
{
const std::string Server = "https://play.example:443";
const std::string OtherServer = "https://other.example:443";

// The banner the client ships has the size the server makes them in; the game's container puts 24 bytes before the JPEG.
std::string BannerJpeg()
{
    constexpr std::size_t ContainerHeader = 24;
    std::ifstream file(std::filesystem::path(MU_TEST_DATA_DIR) /
                           "InGameShopBanner/583.2011.001/20110314VG0RO1MJ5IMOVFML.OZJ",
                       std::ios::binary);
    REQUIRE(file.is_open());
    return std::string(std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>()).substr(ContainerHeader);
}

std::string Info(const std::string& version, const std::string& link)
{
    return R"({"hasCustomBanner":true,"version":")" + version + R"(","linkPath":")" + link + R"("})";
}

// A website that answers with these bodies, and notes what it was asked.
struct Website
{
    std::string info;
    std::string image;
    std::vector<std::string> asked;

    HttpGetFn Fetcher()
    {
        return [this](const std::string& url, long) -> HttpFetchResult
        {
            asked.push_back(url);
            const std::string& body = url.find("/image?") == std::string::npos ? info : image;
            HttpFetchResult result;
            result.ok = !body.empty();
            result.body = body;
            return result;
        };
    }
};

HostBannerAnswer Ask(Website& website, const std::string& heldVersion = {})
{
    return GameShop::FetchHostBanner(Server, heldVersion, website.Fetcher());
}

HostBannerAnswer NewImage(const std::string& server, const std::string& version)
{
    HostBannerAnswer answer;
    answer.kind = Kind::NewImage;
    answer.server = server;
    answer.version = version;
    answer.link = "/news.html";
    answer.jpeg = "picture " + version;
    return answer;
}

std::optional<HostBannerAnswer> WaitForAnswer(HostBannerRequest& request)
{
    for (int i = 0; i < 500; ++i)
    {
        if (auto answer = request.Poll())
            return answer;
        std::this_thread::sleep_for(10ms);
    }
    return std::nullopt;
}
} // namespace

TEST_CASE("a host's banner comes from its website [ui][ingameshop]")
{
    Website website{Info("ab12", "/news.html"), BannerJpeg(), {}};

    const HostBannerAnswer answer = Ask(website);
    CHECK(answer.kind == Kind::NewImage);
    CHECK(answer.server == Server);
    CHECK(answer.version == "ab12");
    CHECK(answer.link == "/news.html");
    CHECK(answer.jpeg == website.image);
    CHECK(website.asked == std::vector<std::string>{Server + "/api/website/cash-shop-banner",
                                                    Server + "/api/website/cash-shop-banner/image?v=ab12"});
}

TEST_CASE("an image the client holds isn't asked for again [ui][ingameshop]")
{
    Website website{Info("ab12", "/new.html"), BannerJpeg(), {}};

    const HostBannerAnswer answer = Ask(website, "ab12");
    CHECK(answer.kind == Kind::Unchanged);
    CHECK(answer.link == "/new.html");
    CHECK(website.asked.size() == 1);
}

TEST_CASE("a link to another website is dropped [ui][ingameshop]")
{
    for (const char* link : {"https://other.example/", "//other.example/", "/\\\\other.example/", "javascript:alert(1)"})
    {
        Website website{Info("ab12", link), BannerJpeg(), {}};
        const HostBannerAnswer answer = Ask(website);
        CAPTURE(link);
        CHECK(answer.kind == Kind::NewImage);
        CHECK(answer.link.empty());
    }
}

TEST_CASE("answers a website shouldn't give change nothing [ui][ingameshop]")
{
    const std::string jpeg = BannerJpeg();
    const std::pair<std::string, std::string> cases[] = {
        {"", jpeg},
        {"<html>not found</html>", jpeg},
        {"[]", jpeg},
        {"{}", jpeg},
        {R"({"hasCustomBanner":"yes","version":"ab12"})", jpeg},
        {R"({"hasCustomBanner":true})", jpeg},
        {R"({"hasCustomBanner":true,"version":12})", jpeg},
        {Info("a b&c=/../", ""), jpeg},
        {Info("ab12", ""), ""},
        {Info("ab12", ""), "<html>not found</html>"},
        {Info("ab12", ""), jpeg.substr(0, 40)},
        {Info("ab12", ""), jpeg + std::string(64 * 1024, '\0')},
    };
    for (const auto& [info, image] : cases)
    {
        CAPTURE(info);
        Website website{info, image, {}};
        CHECK(Ask(website).kind == Kind::Failed);
    }

    Website none{R"({"hasCustomBanner":false,"version":"","linkPath":""})", jpeg, {}};
    CHECK(Ask(none).kind == Kind::NoBanner);
}

TEST_CASE("only a JPEG of the banner's size is shown [ui][ingameshop]")
{
    std::string jpeg = BannerJpeg();
    REQUIRE(GameShop::IsHostBannerJpeg(jpeg));

    CHECK_FALSE(GameShop::IsHostBannerJpeg(""));
    CHECK_FALSE(GameShop::IsHostBannerJpeg("\x89PNG\r\n\x1A\n"));

    // A small file can claim a picture that takes gigabytes: the size in the frame header counts.
    const std::size_t frame = jpeg.find(std::string("\x08\x00\x3E\x00\x98", 5));
    REQUIRE(frame != std::string::npos);
    jpeg[frame + 1] = '\xFF';
    CHECK_FALSE(GameShop::IsHostBannerJpeg(jpeg));
}

TEST_CASE("the banner held belongs to one server [ui][ingameshop]")
{
    HostBanner banner;
    CHECK_FALSE(banner.SetServer(Server));
    REQUIRE(banner.Apply(NewImage(Server, "1")));
    CHECK(banner.Jpeg() == "picture 1");

    SUBCASE("a new version replaces it")
    {
        CHECK(banner.Apply(NewImage(Server, "2")));
        CHECK(banner.Jpeg() == "picture 2");
        CHECK(banner.Version() == "2");
    }
    SUBCASE("a banner the host removed is gone")
    {
        HostBannerAnswer none;
        none.kind = Kind::NoBanner;
        none.server = Server;
        CHECK(banner.Apply(none));
        CHECK(banner.Jpeg().empty());
        CHECK(banner.Version().empty());
        CHECK(banner.Link().empty());
    }
    SUBCASE("a website that doesn't answer leaves it")
    {
        HostBannerAnswer failed;
        failed.server = Server;
        CHECK_FALSE(banner.Apply(failed));
        CHECK(banner.Jpeg() == "picture 1");
    }
    SUBCASE("the same image with another link")
    {
        HostBannerAnswer same;
        same.kind = Kind::Unchanged;
        same.server = Server;
        same.version = "1";
        CHECK_FALSE(banner.Apply(same));
        CHECK(banner.Jpeg() == "picture 1");
        CHECK(banner.Link().empty());
    }
    SUBCASE("another server never shows it, nor a late answer of the first one")
    {
        CHECK(banner.SetServer(OtherServer));
        CHECK(banner.Jpeg().empty());
        CHECK(banner.Version().empty());
        CHECK_FALSE(banner.Apply(NewImage(Server, "2")));
        CHECK(banner.Jpeg().empty());
    }
}

TEST_CASE("the request doesn't hold up the caller, and may outlive the shop [ui][ingameshop]")
{
    struct Gate
    {
        std::mutex mutex;
        std::condition_variable changed;
        bool open = false;
        std::atomic<bool> sawCancel{false};
        std::atomic<bool> finished{false};

        void Open()
        {
            {
                const std::lock_guard lock(mutex);
                open = true;
            }
            changed.notify_all();
        }
    };
    const auto gate = std::make_shared<Gate>();
    // A website that answers only when told to: "no banner of its own".
    const HostBannerRequest::MakeFetcher slowWebsite = [gate](std::shared_ptr<const std::atomic<bool>> cancelled)
    {
        return [gate, cancelled](const std::string&, long) -> HttpFetchResult
        {
            std::unique_lock lock(gate->mutex);
            gate->changed.wait(lock, [&] { return gate->open; });
            gate->sawCancel = cancelled->load();
            gate->finished = true;
            HttpFetchResult result;
            result.ok = true;
            result.body = R"({"hasCustomBanner":false})";
            return result;
        };
    };

    SUBCASE("the answer comes later, once")
    {
        HostBannerRequest request;
        request.Start(Server, {}, slowWebsite);
        CHECK_FALSE(request.Poll().has_value());
        gate->Open();
        const auto answer = WaitForAnswer(request);
        REQUIRE(answer.has_value());
        CHECK(answer->kind == Kind::NoBanner);
        CHECK(answer->server == Server);
        CHECK_FALSE(request.Poll().has_value());
    }
    SUBCASE("the shop is destroyed while the website is still thinking")
    {
        const auto start = std::chrono::steady_clock::now();
        {
            HostBannerRequest request;
            request.Start(Server, {}, slowWebsite);
        }
        CHECK(std::chrono::steady_clock::now() - start < 1s);
        gate->Open();
        for (int i = 0; i < 500 && !gate->finished; ++i)
            std::this_thread::sleep_for(10ms);
        CHECK(gate->finished);
        CHECK(gate->sawCancel);
    }
    SUBCASE("a cancelled request gives no answer")
    {
        HostBannerRequest request;
        request.Start(Server, {}, slowWebsite);
        request.Cancel();
        gate->Open();
        std::this_thread::sleep_for(50ms);
        CHECK_FALSE(request.Poll().has_value());
    }
}

namespace
{
struct TextureRequests : Rml::RenderInterface
{
    std::vector<Rml::String> sources;

    Rml::CompiledGeometryHandle CompileGeometry(Rml::Span<const Rml::Vertex>, Rml::Span<const int>) override { return 1; }
    void RenderGeometry(Rml::CompiledGeometryHandle, Rml::Vector2f, Rml::TextureHandle) override {}
    void ReleaseGeometry(Rml::CompiledGeometryHandle) override {}
    Rml::TextureHandle LoadTexture(Rml::Vector2i& size, const Rml::String& source) override
    {
        sources.push_back(source);
        size = {152, 62};
        return 1;
    }
    Rml::TextureHandle GenerateTexture(Rml::Span<const Rml::byte>, Rml::Vector2i) override { return 1; }
    void ReleaseTexture(Rml::TextureHandle) override {}
    void EnableScissorRegion(bool) override {}
    void SetScissorRegion(Rml::Rectanglei) override {}
};
} // namespace

TEST_CASE("each picture in memory reaches the renderer under a source of its own [ui][rmlui][image]")
{
    TextureRequests renderer;
    Rml::SetRenderInterface(&renderer);
    REQUIRE(Rml::Initialise());
    {
        Rml::Context* context = Rml::CreateContext("memory-image", {640, 480});
        REQUIRE(context != nullptr);
        auto* document = context->LoadDocumentFromMemory("<rml><head></head><body><img id='banner'/></body></rml>",
                                                         "Data/Interface/RmlUi/in_game_shop.rml");
        REQUIRE(document != nullptr);
        document->Show();
        const auto show = [&](const Rml::String& source)
        {
            document->GetElementById("banner")->SetAttribute("src", source);
            context->Update();
            context->Render();
        };

        UI::RmlBridge::MemoryImage image;
        CHECK(image.Source().empty());
        image.Set("first", "jpg");
        const Rml::String first = image.Source();
        show(first);
        REQUIRE(renderer.sources.size() == 1);
        REQUIRE(UI::RmlBridge::MemoryImage::Find(renderer.sources[0]) != nullptr);
        CHECK(*UI::RmlBridge::MemoryImage::Find(renderer.sources[0]) == "first");

        // RmlUi keeps what it loaded for a source, so a new version under the old one would never show.
        image.Set("second", "jpg");
        CHECK(image.Source() != first);
        CHECK(UI::RmlBridge::MemoryImage::Find(first) == nullptr);
        show(image.Source());
        REQUIRE(renderer.sources.size() == 2);
        REQUIRE(UI::RmlBridge::MemoryImage::Find(renderer.sources[1]) != nullptr);
        CHECK(*UI::RmlBridge::MemoryImage::Find(renderer.sources[1]) == "second");

        image.Set({}, {});
        CHECK(image.Source().empty());
    }
    Rml::Shutdown();
    Rml::SetRenderInterface(nullptr);
}
