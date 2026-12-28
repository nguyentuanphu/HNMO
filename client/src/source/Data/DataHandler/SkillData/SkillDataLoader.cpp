#include "stdafx.h"

#include "Data/DataHandler/SkillData/SkillDataLoader.h"
#include "GameLogic/Skills/HnmoSkills.h"
#include "Data/DataHandler/DataFileIO.h"
#include "Data/SeasonData/SeasonDataRoot.h"
#include "Data/GameData/SkillData/SkillStructs.h"
#include "Core/Globals/_struct.h"
#include "Core/Globals/_define.h"
#include "Engine/Object/ZzzInfomation.h"
#include "Data/Translation/MultiLanguage.h"

#include <cwctype>
#include <string>

#ifdef _EDITOR
#include "../MuEditor/UI/Console/MuEditorConsoleUI.h"
#include "Core/Utilities/StringUtils.h"
#include <string>
#endif

// External references
extern SKILL_ATTRIBUTE* SkillAttribute;
extern HWND g_hWnd;

namespace
{
std::wstring s_lastSkillFile;
constexpr long kSeasonNineSkillRecordSize = 112;

bool EndsWithCaseInsensitive(const std::wstring& text, const wchar_t* suffix)
{
    const size_t suffixLen = wcslen(suffix);
    if (text.size() < suffixLen)
        return false;
    const size_t offset = text.size() - suffixLen;
    for (size_t i = 0; i < suffixLen; ++i)
    {
        if (std::towlower(text[offset + i]) != std::towlower(suffix[i]))
            return false;
    }
    return true;
}

void OverlaySeasonNineSkillBmd(const std::wstring& baseFileName)
{
    if (baseFileName.size() < 5)
        return;
    std::wstring s9Path;
    if ((baseFileName[0] == L'D' || baseFileName[0] == L'd') &&
        (baseFileName[1] == L'a' || baseFileName[1] == L'A') &&
        (baseFileName[2] == L't' || baseFileName[2] == L'T') &&
        (baseFileName[3] == L'a' || baseFileName[3] == L'A') &&
        (baseFileName[4] == L'\\' || baseFileName[4] == L'/'))
    {
        s9Path = L"Data_S9" + baseFileName.substr(4);
    }
    else
    {
        return;
    }

    FILE* fp = Data::SeasonData::OpenReadPakOrDisk(s9Path.c_str());
    if (fp == nullptr)
        return;

    fseek(fp, 0, SEEK_END);
    const long fileSize = ftell(fp);
    fseek(fp, 0, SEEK_SET);
    const long expectedSize = kSeasonNineSkillRecordSize * MAX_BMD_SKILLS + static_cast<long>(sizeof(DWORD));
    if (fileSize != expectedSize)
    {
        fclose(fp);
        return;
    }

    DataFileIO::IOConfig config;
    config.itemSize = static_cast<int>(kSeasonNineSkillRecordSize);
    config.itemCount = MAX_BMD_SKILLS;
    config.checksumKey = 0x5A18;
    config.decryptRecord = [](BYTE* data, int size) { BuxConvert(data, size); };

    DWORD dwCheckSum = 0;
    auto buffer = DataFileIO::ReadBuffer(fp, config, &dwCheckSum);
    fclose(fp);
    if (!buffer || !DataFileIO::VerifyChecksum(buffer.get(), config, dwCheckSum))
        return;

    DataFileIO::DecryptBuffer(buffer.get(), config);
    for (int idx = 618; idx <= 621; ++idx)
    {
        const BYTE* rec = buffer.get() + static_cast<size_t>(idx) * static_cast<size_t>(kSeasonNineSkillRecordSize);
        char nameBuf[MAX_SKILL_NAME] = {};
        memcpy(nameBuf, rec, MAX_SKILL_NAME);
        nameBuf[MAX_SKILL_NAME - 1] = '\0';
        if (nameBuf[0] != '\0')
        {
            CMultiLanguage::ConvertFromUtf8(SkillAttribute[idx].Name, nameBuf, MAX_SKILL_NAME);
        }
    }
}
} // namespace

bool SkillDataLoader::ReloadForActiveSeason()
{
    if (s_lastSkillFile.empty())
        return false;
    std::wstring copy = s_lastSkillFile;
    return Load(copy.data());
}

bool SkillDataLoader::Load(wchar_t* fileName)
{
    if (fileName == nullptr)
        return false;
    s_lastSkillFile = fileName;
    FILE* fp = Data::SeasonData::OpenReadPakOrDisk(fileName);
    if (fp == nullptr)
    {
        wchar_t errorMsg[256];
        mu_swprintf(errorMsg, L"Skill file not found: %ls", fileName);
        DataFileIO::ReportError(errorMsg);
        return false;
    }

    // Get file size to determine structure version
    fseek(fp, 0, SEEK_END);
    long fileSize = ftell(fp);
    fseek(fp, 0, SEEK_SET);

    const int LegacySize = sizeof(SKILL_ATTRIBUTE_FILE_LEGACY);
    const long expectedLegacySize = LegacySize * MAX_BMD_SKILLS + sizeof(DWORD);

    bool isLegacyFormat = (fileSize == expectedLegacySize);
    bool success = false;

#ifdef _EDITOR
    if (isLegacyFormat)
    {
        g_MuEditorConsoleUI.LogEditor("Detected legacy skill format (32-byte names)");
    }
#endif

    if (isLegacyFormat)
    {
        success = LoadLegacyFormat(fp, fileSize);
    }
    else
    {
        success = LoadNewFormat(fp, fileSize);
    }

    fclose(fp);

#ifdef _EDITOR
    if (success)
    {
        // Count non-empty skills (skills with names)
        int skillCount = 0;
        for (int i = 0; i < MAX_BMD_SKILLS; i++)
        {
            if (SkillAttribute[i].Name[0] != L'\0')
            {
                skillCount++;
            }
        }

        wchar_t successMsg[256];
        mu_swprintf(successMsg, L"Loaded %d skills from %ls", skillCount, fileName);
        g_MuEditorConsoleUI.LogEditor(StringUtils::WideToNarrow(successMsg));
    }
#endif

    if (success)
    {
        const bool isSeasonNine = (Data::SeasonData::ActiveSeason() == Data::SeasonData::Season::SeasonNine);
        const bool isVietnamese = EndsWithCaseInsensitive(s_lastSkillFile, L"_vtm.bmd");
        if (isSeasonNine && !isVietnamese)
        {
            OverlaySeasonNineSkillBmd(s_lastSkillFile);
        }
        GameLogic::Skills::Hnmo::PopulateGlobalSkillAttributes(isSeasonNine, isVietnamese);
    }
    return success;
}

template<typename TFileFormat>
bool SkillDataLoader::LoadFormat(FILE* fp, const wchar_t* formatName)
{
    const int Size = sizeof(TFileFormat);

    // Configure I/O
    DataFileIO::IOConfig config;
    config.itemSize = Size;
    config.itemCount = MAX_BMD_SKILLS;
    config.checksumKey = 0x5A18;
    config.decryptRecord = [](BYTE* data, int size) { BuxConvert(data, size); };

    // Read buffer and checksum
    DWORD dwCheckSum;
    auto buffer = DataFileIO::ReadBuffer(fp, config, &dwCheckSum);
    if (!buffer)
    {
        std::wstring errorMsg = L"Failed to read skill file (";
        errorMsg += formatName;
        errorMsg += L").";
        DataFileIO::ReportError(errorMsg.c_str());
        return false;
    }

    // Verify checksum
    if (!DataFileIO::VerifyChecksum(buffer.get(), config, dwCheckSum))
    {
        std::wstring errorMsg = L"Skill file corrupted (";
        errorMsg += formatName;
        errorMsg += L").";
        DataFileIO::ReportError(errorMsg.c_str());
        return false;
    }

    // Decrypt buffer
    DataFileIO::DecryptBuffer(buffer.get(), config);

    // Copy skills
    BYTE* pSeek = buffer.get();
    for (int i = 0; i < MAX_BMD_SKILLS; i++)
    {
        TFileFormat source;
        memcpy(&source, pSeek, sizeof(source));
        CopySkillAttributeFromSource(SkillAttribute[i], source);
        pSeek += Size;
    }

    return true;
}

bool SkillDataLoader::LoadLegacyFormat(FILE* fp, long fileSize)
{
    return LoadFormat<SKILL_ATTRIBUTE_FILE_LEGACY>(fp, L"legacy format");
}

bool SkillDataLoader::LoadNewFormat(FILE* fp, long fileSize)
{
    return LoadFormat<SKILL_ATTRIBUTE_FILE>(fp, L"new format");
}
