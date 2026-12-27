#pragma once

#include "Core/Globals/_enum.h"

class CHARACTER;

namespace GameLogic::Combat
{
// Returns the action a caster should play for a skill so mounted riders stay in
// the saddle outside safe zones across all four mounts (Fenrir 97, Uniria 68,
// Dinorant 69, Dark Horse 86), falling back to `onFoot` on foot or in a safe zone.
// Callers with dedicated mount clips (such as SetPlayerMagic's PLAYER_RIDE_SKILL
// 155 or Summoner/Dark Lord mount tracks) pass those overrides; Dark Horse always
// stays on 86 unless overridden.
int ResolveRiderAwareAction(const CHARACTER* c,
                            int onFoot,
                            int fenrir = PLAYER_FENRIR_ATTACK_MAGIC,
                            int uniria = PLAYER_SKILL_RIDER,
                            int dinorant = PLAYER_SKILL_RIDER_FLY,
                            int darkHorse = PLAYER_ATTACK_RIDE_ATTACK_MAGIC);

void SetRiderAwareAction(CHARACTER* c,
                         int onFoot,
                         int fenrir = PLAYER_FENRIR_ATTACK_MAGIC,
                         int uniria = PLAYER_SKILL_RIDER,
                         int dinorant = PLAYER_SKILL_RIDER_FLY,
                         int darkHorse = PLAYER_ATTACK_RIDE_ATTACK_MAGIC);

// Server animation byte (AT_RAGEBUFF_1 or AT_RAGEBUFF_2) for a Rage Fighter's
// party buff cast: uses the remembered on-foot roll while mounted so the
// two buff animations still alternate instead of repeating AT_RAGEBUFF_2.
BYTE RageBuffAnimationAction(const CHARACTER* c);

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
