#pragma once

#include <filesystem>
#include <string>

// Points GameConfig at an isolated temporary config.ini for the scope of the test and restores
// the original config path and settings on destruction.
class ExecutableConfigFile
{
public:
    ExecutableConfigFile();
    ~ExecutableConfigFile();
    ExecutableConfigFile(const ExecutableConfigFile&) = delete;
    ExecutableConfigFile& operator=(const ExecutableConfigFile&) = delete;

    void Write(const std::string& text) const;
    // 2 when the key is missing.
    [[nodiscard]] int ReadRender(const std::string& key) const;

private:
    std::filesystem::path m_previousPath;
    std::filesystem::path m_tempDir;
    std::filesystem::path m_path;
};
