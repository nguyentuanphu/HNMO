#include "stdafx.h"
#include "ExecutableConfigFile.h"

#include "Core/Platform/WinCompat.h"
#include "Core/Platform/WinIni.h"
#include "Data/GameConfig/GameConfig.h"

#include <atomic>
#include <fstream>
#include <system_error>

namespace
{
std::atomic<unsigned long long> g_configFileCounter{0};
}

ExecutableConfigFile::ExecutableConfigFile()
{
    GameConfig& config = GameConfig::GetInstance();
    m_previousPath = config.GetConfigPath();
    const unsigned long long seq = ++g_configFileCounter;
    m_tempDir = std::filesystem::temp_directory_path() /
                ("mu_test_config_" + std::to_string(GetCurrentProcessId()) + "_" + std::to_string(seq));
    std::filesystem::create_directories(m_tempDir);
    m_path = m_tempDir / "config.ini";
    config.SetConfigPathForTests(m_path);
}

ExecutableConfigFile::~ExecutableConfigFile()
{
    GameConfig& config = GameConfig::GetInstance();
    config.SetConfigPathForTests(m_previousPath);
    config.Load();
    std::error_code ignored;
    std::filesystem::remove_all(m_tempDir, ignored);
}

void ExecutableConfigFile::Write(const std::string& text) const
{
    std::error_code ignored;
    if (!m_path.parent_path().empty())
    {
        std::filesystem::create_directories(m_path.parent_path(), ignored);
    }
    std::ofstream file(m_path, std::ios::binary | std::ios::trunc);
    file << text;
}

int ExecutableConfigFile::ReadRender(const std::string& key) const
{
    const std::wstring wideKey(key.begin(), key.end());
    return static_cast<int>(GetPrivateProfileIntW(L"Render", wideKey.c_str(), 2, m_path.wstring().c_str()));
}
