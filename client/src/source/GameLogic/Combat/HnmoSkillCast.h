#pragma once

// Casts and renders HNMO's custom skills (700-727, GameLogic/Skills/HnmoSkills.h).

#include "Core/Globals/_enum.h"

struct CHARACTER;

namespace GameLogic::Combat
{
void CastHnmoSkill(CHARACTER* c, ActionSkillType skill, float distance, bool resumed = false);
void ShowHnmoSkill(CHARACTER* caster, CHARACTER* target, int skill, int cellX, int cellY);
} // namespace GameLogic::Combat
