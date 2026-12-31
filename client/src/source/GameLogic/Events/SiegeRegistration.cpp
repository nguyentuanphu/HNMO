#include "stdafx.h"

#include "GameLogic/Events/SiegeRegistration.h"

#include "Character/CharacterManager.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Guild/GuildTypes.h"

CSiegeRegistration g_SiegeRegistration;

bool CSiegeRegistration::IsSufficientDeclareLevel() const
{
    if (Hero->GuildStatus != G_MASTER)
        return false;

    // The server adds the master level, which counts after a reset too.
    return CharacterAttribute->Level + gCharacterManager.GetHeroMasterLevel() >= DeclareLevel;
}
