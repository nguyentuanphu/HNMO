#include "stdafx.h"
#include "ExecutableConfigFile.h"

#include "Core/Platform/WinCompat.h"
#include "Core/Platform/WinIni.h"
#include "Data/GameConfig/GameConfig.h"

#include <fstream>
#include <iterator>
#include <system_error>

ExecutableConfigFile::ExecutableConfigFile()
    : m_path(GameConfig::GetInstance().GetConfigPath())
{
    std::error_code ec;
    const std::filesystem::path parent = m_path.parent_path();
    m_parentExisted = parent.empty() || std::filesystem::exists(parent, ec);

    std::ifstream file(m_path, std::ios::binary);
    m_existed = file.is_open();
    if (m_existed)
    {
        m_content.assign(std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>());
    }
}

ExecutableConfigFile::~ExecutableConfigFile()
{
    const std::filesystem::path parent = m_path.parent_path();
    if (m_existed)
    {
        if (!parent.empty())
        {
            std::error_code ignored;
            std::filesystem::create_directories(parent, ignored);
        }
        std::ofstream file(m_path, std::ios::binary | std::ios::trunc);
        file.write(m_content.data(), static_cast<std::streamsize>(m_content.size()));
    }
    else
    {
        std::error_code ignored;
        std::filesystem::remove(m_path, ignored);
        if (!m_parentExisted && !parent.empty())
        {
            std::filesystem::remove(parent, ignored);
        }
    }
    GameConfig::GetInstance().Load();
}

void ExecutableConfigFile::Write(const std::string& text) const
{
    const std::filesystem::path parent = m_path.parent_path();
    if (!parent.empty())
    {
        std::error_code ignored;
        std::filesystem::create_directories(parent, ignored);
    }
    std::ofstream file(m_path, std::ios::trunc);
    file << text;
}

int ExecutableConfigFile::ReadRender(const std::string& key) const
{
    const std::wstring wideKey(key.begin(), key.end());
    return static_cast<int>(GetPrivateProfileIntW(L"Render", wideKey.c_str(), 2, m_path.wstring().c_str()));
}
