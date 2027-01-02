#include "stdafx.h"
#include "Network/Server/ClientDeviceId.h"

#include <string>

#include "App/Platform/Windows/Winmain.h"
#include "Data/GameConfig/GameConfig.h"
#include "Network/Server/WSclient.h"

void SendClientDeviceId()
{
    if (IsWatchMode())
    {
        return;
    }

    if (SocketClient == nullptr || SocketClient->ToGameServer() == nullptr)
    {
        return;
    }

    const std::wstring id = GameConfig::GetInstance().GetOrCreateDeviceId();
    if (id.empty())
    {
        return;
    }

    // Only ASCII digits and dashes.
    const std::u16string id16(id.begin(), id.end());
    SocketClient->ToGameServer()->SendHnmoClientDevice(id16.c_str());
}
