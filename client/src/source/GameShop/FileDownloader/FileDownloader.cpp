//************************************************************************
//
// FILE: FileDownloader.cpp
// Migrated from WinINet to libcurl (Story 7.6.6)
//

#include "stdafx.h"
#ifdef KJH_ADD_INGAMESHOP_UI_SYSTEM
#include "GameShop/ShopListManager/interface/FileDownloader.h"
#include "HTTPConnecter.h"
#include "FTPConnecter.h"
#include <GameShop/ShopListManager/interface/PathMethod/Path.h>

#include <thread>
#include <future>
#include <filesystem>
#include <mutex>

namespace
{
void EnsureCurlGlobalInit()
{
    static std::once_flag onceFlag;
    std::call_once(onceFlag, [] { curl_global_init(CURL_GLOBAL_DEFAULT); });
}

constexpr curl_off_t kMaxDownloadFileBytes = 256LL * 1024LL * 1024LL; // 256 MB cap
} // namespace

FileDownloader::FileDownloader(IDownloaderStateEvent* pStateEvent, DownloadServerInfo* pServerInfo,
                               DownloadFileInfo* pFileInfo)
{
    this->m_bBreak = false;
    this->m_pStateEvent = pStateEvent;
    this->m_pServerInfo = pServerInfo;
    this->m_pFileInfo = pFileInfo;
    this->m_pConnecter = nullptr;
    this->m_nFileLength = 0;
}

FileDownloader::~FileDownloader()
{
    this->Release();
}

void FileDownloader::Break()
{
    this->m_bBreak.store(true, std::memory_order_release);
}

size_t FileDownloader::CurlWriteCallback(void* ptr, size_t size, size_t nmemb, void* userdata)
{
    auto* stream = static_cast<std::ofstream*>(userdata);
    size_t bytes = size * nmemb;
    stream->write(static_cast<const char*>(ptr), static_cast<std::streamsize>(bytes));
    return stream->good() ? bytes : 0;
}

int FileDownloader::CurlProgressCallback(void* clientp, curl_off_t dltotal, curl_off_t dlnow, curl_off_t /*ultotal*/,
                                         curl_off_t /*ulnow*/)
{
    auto* downloader = static_cast<FileDownloader*>(clientp);

    if (downloader->m_bBreak.load(std::memory_order_acquire))
        return 1; // Abort transfer

    if (dlnow > 0)
        downloader->SendProgressDownloadFileEvent(static_cast<uint64_t>(dlnow));

    return 0;
}

WZResult FileDownloader::DownloadFile()
{
    this->m_bBreak.store(false, std::memory_order_release);
    this->m_nFileLength = 0;
    this->Release();

    this->m_pConnecter = this->CreateConnecter();

    // Build URL from connecter
    std::string url = this->m_pConnecter->BuildURL();

    // Create local directory structure
    wchar_t* localPath = this->m_pFileInfo->GetLocalFilePath();
    const std::filesystem::path targetPath(localPath);
    const std::filesystem::path tempPath = std::filesystem::path(localPath).concat(L".tmp");

    if (!this->m_pServerInfo->IsOverWrite())
    {
        // Check if file already exists
        std::error_code ec;
        if (std::filesystem::exists(targetPath, ec))
        {
            this->m_Result.SetResult(DL_LOCALFILE_EXISTS, 0,
                                     L"[FileDownloader::DownloadFile] Fail : Local File Exists, FileName = %ls",
                                     this->m_pFileInfo->GetRemoteFilePath());
            return this->m_Result;
        }
    }

    // Create parent directories
    Path::CreateDirectorys(localPath, true);

    // Write to a staging .tmp file so failed/aborted downloads never corrupt existing cached files.
    std::error_code ec;
    std::filesystem::remove(tempPath, ec);
    this->m_LocalFile.open(tempPath, std::ios::binary | std::ios::trunc);
    if (!this->m_LocalFile.is_open())
    {
        this->m_Result.SetResult(DL_CREATE_LOCALFILE, 0,
                                 L"[FileDownloader::DownloadFile] Fail : CreateFile, FileName = %ls",
                                 this->m_pFileInfo->GetRemoteFilePath());
        return this->m_Result;
    }

    EnsureCurlGlobalInit();
    CURL* curl = curl_easy_init();
    if (!curl)
    {
        this->m_LocalFile.close();
        std::filesystem::remove(tempPath, ec);
        this->m_Result.SetResult(DL_CREATE_SESSION, 0, L"[FileDownloader::DownloadFile] Fail : curl_easy_init");
        return this->m_Result;
    }

    // Set URL & safe transfer limits
    bool optionsOk = curl_easy_setopt(curl, CURLOPT_URL, url.c_str()) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_WRITEFUNCTION, FileDownloader::CurlWriteCallback) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_WRITEDATA, &this->m_LocalFile) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_XFERINFOFUNCTION, FileDownloader::CurlProgressCallback) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_XFERINFODATA, this) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_NOPROGRESS, 0L) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_NOSIGNAL, 1L) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_LOW_SPEED_LIMIT, 1L) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_LOW_SPEED_TIME, 30L) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_MAXFILESIZE_LARGE, kMaxDownloadFileBytes) == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_PROTOCOLS_STR, "http,https,ftp,ftps") == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_REDIR_PROTOCOLS_STR, "http,https,ftp,ftps") == CURLE_OK
        && curl_easy_setopt(curl, CURLOPT_MAXREDIRS, 5L) == CURLE_OK;

    // Timeouts (AC-STD-12: no hangs on network stalls)
    uint32_t connectTimeout = this->m_pServerInfo->GetConnectTimeout();
    if (connectTimeout > 0)
    {
        optionsOk = optionsOk && curl_easy_setopt(curl, CURLOPT_CONNECTTIMEOUT_MS, static_cast<long>(connectTimeout)) == CURLE_OK;
    }
    else
    {
        optionsOk = optionsOk && curl_easy_setopt(curl, CURLOPT_CONNECTTIMEOUT, 30L) == CURLE_OK;
    }
    optionsOk = optionsOk && curl_easy_setopt(curl, CURLOPT_TIMEOUT, 300L) == CURLE_OK;

    if (!optionsOk)
    {
        curl_easy_cleanup(curl);
        this->m_LocalFile.close();
        std::filesystem::remove(tempPath, ec);
        this->m_Result.SetResult(DL_CREATE_SESSION, 0, L"[FileDownloader::DownloadFile] Fail : curl_easy_setopt");
        this->SendCompletedDownloadFileEvent(this->m_Result);
        return this->m_Result;
    }

    // Apply protocol-specific configuration
    this->m_pConnecter->ConfigureCurl(curl);

    // Notify start
    this->SendStartedDownloadFileEvent(0);

    // Perform download (optionally with timeout thread)
    CURLcode res;
    if (connectTimeout > 0)
    {
        // Use async for timeout support
        auto future = std::async(std::launch::async, [curl]() { return curl_easy_perform(curl); });

        auto status = future.wait_for(std::chrono::milliseconds(connectTimeout + 60000));
        if (status == std::future_status::timeout)
        {
            this->m_bBreak.store(true, std::memory_order_release);
            res = future.get(); // Wait for curl to abort via progress callback
        }
        else
        {
            res = future.get();
        }
    }
    else
    {
        res = curl_easy_perform(curl);
    }

    // Get file size info
    curl_off_t downloadSize = 0;
    curl_easy_getinfo(curl, CURLINFO_SIZE_DOWNLOAD_T, &downloadSize);
    this->m_nFileLength = static_cast<uint64_t>(downloadSize);
    this->m_pFileInfo->SetFileLength(this->m_nFileLength);

    // Check result
    if (res == CURLE_OK)
    {
        long httpCode = 0;
        curl_easy_getinfo(curl, CURLINFO_RESPONSE_CODE, &httpCode);

        if (httpCode >= 400)
        {
            this->m_Result.SetResult(DL_HTTP_STATUS_NOT_OK, static_cast<uint32_t>(httpCode),
                                     L"[FileDownloader::DownloadFile] Fail : HTTP status %ld", httpCode);
        }
        else
        {
            this->m_Result.SetSuccessResult();
        }
    }
    else if (res == CURLE_ABORTED_BY_CALLBACK)
    {
        this->m_Result.SetResult(WZ_USER_BREAK, 0, L"[FileDownloader] User Break");
    }
    else if (res == CURLE_OPERATION_TIMEDOUT)
    {
        this->m_Result.SetResult(DL_CONNECTION_TIMEOUT, 0,
                                 L"[FileDownloader::DownloadFile] Fail : TIMEOUT, FileName = %ls",
                                 this->m_pFileInfo->GetRemoteFilePath());
    }
    else
    {
        this->m_Result.SetResult(DL_CREATE_CONNECTION, static_cast<uint32_t>(res),
                                 L"[FileDownloader::DownloadFile] Fail : curl error %d", static_cast<int>(res));
    }

    curl_easy_cleanup(curl);
    this->m_LocalFile.flush();
    const bool streamOk = this->m_LocalFile.good();
    this->m_LocalFile.close();

    if (this->m_Result.IsSuccess() && !streamOk)
    {
        this->m_Result.SetResult(DL_WRITE_LOCALFILE, 0,
                                 L"[FileDownloader::DownloadFile] Fail : Write local file, FileName = %ls",
                                 this->m_pFileInfo->GetRemoteFilePath());
    }

    if (this->m_Result.IsSuccess())
    {
        // Clear read-only on target only right before atomic swap.
        auto perms = std::filesystem::status(targetPath, ec).permissions();
        if (!ec && (perms & std::filesystem::perms::owner_write) == std::filesystem::perms::none)
        {
            std::filesystem::permissions(targetPath, std::filesystem::perms::owner_write,
                                         std::filesystem::perm_options::add, ec);
        }
        std::filesystem::rename(tempPath, targetPath, ec);
        if (ec)
        {
            std::filesystem::remove(targetPath, ec);
            ec.clear();
            std::filesystem::rename(tempPath, targetPath, ec);
        }
        if (ec)
        {
            std::filesystem::remove(tempPath, ec);
            this->m_Result.SetResult(DL_CREATE_LOCALFILE, 0,
                                     L"[FileDownloader::DownloadFile] Fail : Replace local file, FileName = %ls",
                                     this->m_pFileInfo->GetRemoteFilePath());
        }
    }
    else
    {
        std::filesystem::remove(tempPath, ec);
    }

    this->SendCompletedDownloadFileEvent(this->m_Result);

    return this->m_Result;
}

bool FileDownloader::CanBeContinue()
{
    if (this->m_bBreak.load(std::memory_order_acquire))
        this->m_Result.SetResult(WZ_USER_BREAK, WZ_SUCCESS, L"[FileDownloader] User Break");
    return this->m_Result.IsSuccess();
}

void FileDownloader::Release()
{
    if (this->m_LocalFile.is_open())
        this->m_LocalFile.close();

    SAFE_DELETE(m_pConnecter);
}

IConnecter* FileDownloader::CreateConnecter()
{
    if (m_pServerInfo->GetDownloaderType() == HTTP)
    {
        return new HTTPConnecter(m_pServerInfo, m_pFileInfo);
    }
    else
    {
        return new FTPConnecter(m_pServerInfo, m_pFileInfo);
    }
}

void FileDownloader::SendStartedDownloadFileEvent(uint64_t nFileLength)
{
    if (this->m_pStateEvent != nullptr)
    {
        this->m_pStateEvent->OnStartedDownloadFile(this->m_pFileInfo->GetFileName(), nFileLength);
    }
}

void FileDownloader::SendCompletedDownloadFileEvent(WZResult wzResult)
{
    if (this->m_pStateEvent != nullptr)
    {
        this->m_pStateEvent->OnCompletedDownloadFile(this->m_pFileInfo->GetFileName(), wzResult);
    }
}

void FileDownloader::SendProgressDownloadFileEvent(uint64_t nTotalBytesRead)
{
    if (this->m_pStateEvent != nullptr)
    {
        this->m_pStateEvent->OnProgressDownloadFile(this->m_pFileInfo->GetFileName(), nTotalBytesRead);
    }
}

#endif
