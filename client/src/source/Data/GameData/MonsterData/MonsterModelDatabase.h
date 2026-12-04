#pragma once

#include "Data/GameData/MonsterData/MonsterModelDefinition.h"

#include <optional>
#include <span>
#include <vector>

namespace Data::Monsters
{
// The model list in memory: one entry per model slot of the monster and NPC
// ranges, found with one array read. Built once at startup; the monster
// editor changes it afterwards.
class MonsterModelDatabase
{
public:
    static MonsterModelDatabase& GetInstance();

    // Replaces all models. Models whose slot is not a slot of the monster
    // area are skipped (the file's reader reports them).
    void Build(std::span<const MonsterModelDefinition> models);

    // The models only a season's realm uses (Data/Monsters/Season9/Models.json), kept apart from the model
    // list (the base game's): found only while SetSeasonModelsActive is on, for a slot the list has no
    // entry for. GetAll and the editor never see them.
    void SetSeasonModels(std::span<const MonsterModelDefinition> models);
    void SetSeasonModelsActive(bool active);

    // The model of the slot; nullptr for a slot without an entry.
    const MonsterModelDefinition* Find(int slot) const;

    // The models of the list (not the season's), sorted by slot.
    std::vector<const MonsterModelDefinition*> GetAll() const;
    // The season's models for slots the list has no entry for, sorted by slot, whether the season plays or not.
    std::vector<const MonsterModelDefinition*> GetSeasonModels() const;

#ifdef _EDITOR
    // The monster editor's changes of one slot.
    void Set(const MonsterModelDefinition& model);
    void Remove(int slot);
#endif

    // Counts the changes (Build, and the editor's Set and Remove).
    int GetVersion() const
    {
        return m_version;
    }

private:
    static std::optional<size_t> IndexOf(int slot);

    std::vector<std::optional<MonsterModelDefinition>> m_models;
    std::vector<std::optional<MonsterModelDefinition>> m_seasonModels;
    bool m_seasonActive = false;
    int m_version = 0;
};
} // namespace Data::Monsters

#define g_MonsterModelDatabase Data::Monsters::MonsterModelDatabase::GetInstance()
