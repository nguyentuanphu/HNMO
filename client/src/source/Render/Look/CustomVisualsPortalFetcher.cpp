// <copyright file="CustomVisualsPortalFetcher.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "stdafx.h"
#include "Render/Look/CustomVisualsPortalFetcher.h"

#include "Data/GameConfig/GameConfig.h"
#include "Render/Look/CustomVisualsClient.h"

#include <curl/curl.h>

#include <string>
#include <string_view>

namespace Render::Look
{
namespace
{
struct BoundedBody
{
    std::string data;
    bool overflow = false;
};

size_t WriteBoundedCallback(char* ptr, size_t size, size_t nmemb, void* userdata)
{
    auto* body = static_cast<BoundedBody*>(userdata);
    const size_t bytes = size * nmemb;
    if (body->data.size() + bytes > kMaxCombinedCustomVisualsBytes)
    {
        body->overflow = true;
        return 0;
    }
    body->data.append(ptr, bytes);
    return bytes;
}

std::string FetchCustomVisualsSlice(std::string_view seasonCode, std::string_view ifNoneMatchEtag)
{
    const auto& cfg = GameConfig::GetInstance();
    const std::string host = cfg.GetEffectiveWebHostUtf8();
    const std::string scheme = cfg.GetEffectiveWebSchemeUtf8();
    const int port = cfg.GetEffectiveWebPort();
    if (host.empty() || port <= 0)
    {
        return {};
    }

    const std::string url = scheme + "://" + host + ":" + std::to_string(port) +
                            "/portal/custom-visuals?season=" + std::string(seasonCode);

    CURL* curl = curl_easy_init();
    if (curl == nullptr)
    {
        return {};
    }

    BoundedBody body;
    struct curl_slist* headers = nullptr;
    if (!ifNoneMatchEtag.empty())
    {
        const std::string hdr = "If-None-Match: " + std::string(ifNoneMatchEtag);
        headers = curl_slist_append(headers, hdr.c_str());
        curl_easy_setopt(curl, CURLOPT_HTTPHEADER, headers);
    }

    curl_easy_setopt(curl, CURLOPT_URL, url.c_str());
    curl_easy_setopt(curl, CURLOPT_WRITEFUNCTION, WriteBoundedCallback);
    curl_easy_setopt(curl, CURLOPT_WRITEDATA, &body);
    curl_easy_setopt(curl, CURLOPT_TIMEOUT, 2L);
    curl_easy_setopt(curl, CURLOPT_CONNECTTIMEOUT, 1L);
    curl_easy_setopt(curl, CURLOPT_FOLLOWLOCATION, 0L);
    curl_easy_setopt(curl, CURLOPT_NOSIGNAL, 1L);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYPEER, 1L);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYHOST, 2L);

    const CURLcode rc = curl_easy_perform(curl);
    long httpCode = 0;
    curl_easy_getinfo(curl, CURLINFO_RESPONSE_CODE, &httpCode);
    if (headers != nullptr)
    {
        curl_slist_free_all(headers);
    }
    curl_easy_cleanup(curl);

    if (rc != CURLE_OK || body.overflow || httpCode != 200)
    {
        return {};
    }
    return body.data;
}
} // namespace

void InstallCustomVisualsPortalFetcher()
{
    static bool s_installed = false;
    if (s_installed)
    {
        return;
    }
    s_installed = true;
    GlobalCustomVisualsClient().SetSliceFetcher(&FetchCustomVisualsSlice);
}
} // namespace Render::Look
