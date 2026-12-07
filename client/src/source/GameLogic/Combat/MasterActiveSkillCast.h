#pragma once

#include "Core/Globals/_enum.h"

class CHARACTER;

namespace GameLogic::Combat
{
// Casts one of the rank 6-9 active master skills (GameLogic/Skills/MasterActiveSkills.h) for the hero: checks its mana,
// AG, energy, weapon and cool time, walks into range when the aim is too far, sends the request the server takes
// (AreaSkill at the aimed cell, or TargetedSkill) and plays the hero's action. Does nothing for any other skill.
// `resumed`: the cast where a walk toward its aim ended (MOVEMENT_SKILL), which keeps the walk's target.
void CastMasterActiveSkill(CHARACTER* c, ActionSkillType skill, float distance, bool resumed = false);

// Plays a rank 6-9 active skill the server showed: another caster's action, and the skill's effect for every caster
// (the hero's own cast too). `target` is the TargetedSkill's target (null for an area skill); `cellX`/`cellY` the
// AreaSkill's aimed cell.
void ShowMasterActiveSkill(CHARACTER* caster, CHARACTER* target, int skill, int cellX, int cellY);
} // namespace GameLogic::Combat
