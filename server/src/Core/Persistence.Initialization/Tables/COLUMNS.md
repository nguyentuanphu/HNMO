# Columns of the tables

`GameTableWriter.Describe` makes this file; a test compares it.

- `-> X`: the identifier of a row of `X.json`, `null` if there is none. `-> X!`: never `null`.
- `[-> X]`: a list of identifiers, `[]` if empty.
- `owns`: the other row belongs to this one, and to no other.
- `?`: can be `null`. All others can't.

## Game

### GameConfiguration.json

- `Id`: identifier
- `DuelConfiguration`: owns -> DuelConfiguration
- `JewelMixes`: owns [-> JewelMix]
- `WarpList`: owns [-> WarpInfo]
- `DropItemGroups`: owns [-> DropItemGroup]
- `Skills`: owns [-> Skill]
- `CharacterClasses`: owns [-> CharacterClass]
- `Items`: owns [-> ItemDefinition]
- `ItemLevelBonusTables`: owns [-> ItemLevelBonusTable]
- `WeightedValueTables`: owns [-> WeightedValueTable]
- `ItemStatProfiles`: owns [-> ItemStatProfile]
- `ItemPriceDefinitions`: owns [-> ItemPriceDefinition]
- `ItemSlotTypes`: owns [-> ItemSlotType]
- `ItemOptions`: owns [-> ItemOptionDefinition]
- `ItemOptionTypes`: owns [-> ItemOptionType]
- `ItemSetGroups`: owns [-> ItemSetGroup]
- `ItemOptionCombinationBonuses`: owns [-> ItemOptionCombinationBonus]
- `Maps`: owns [-> GameMapDefinition]
- `Monsters`: owns [-> MonsterDefinition]
- `Attributes`: owns [-> AttributeDefinition]
- `MagicEffects`: owns [-> MagicEffectDefinition]
- `MasterSkillRoots`: owns [-> MasterSkillRoot]
- `GlobalAttributeCombinations`: owns [-> AttributeRelationship]
- `GlobalBaseAttributeValues`: owns [-> ConstValueAttribute]
- `MiniGameDefinitions`: owns [-> MiniGameDefinition]
- `CastleSiegeConfiguration`: owns -> CastleSiegeConfiguration
- `CashShopConfiguration`: owns -> CashShopConfiguration

### DuelConfiguration.json

- `Id`: identifier
- `MaximumScore`: Int32
- `EntranceFee`: Int32
- `MinimumCharacterLevel`: Int32
- `MaximumSpectatorsPerDuelRoom`: Int32
- `Exit`: -> ExitGate
- `DuelAreas`: owns [-> DuelArea]

### JewelMix.json

- `Id`: identifier
- `Number`: Byte
- `SingleJewel`: -> ItemDefinition
- `MixedJewel`: -> ItemDefinition

### WarpInfo.json

- `Id`: identifier
- `Index`: Int32
- `Name`: LocalizedString
- `Costs`: Int32
- `LevelRequirement`: Int32
- `Gate`: -> ExitGate!

### DropItemGroup.json

- `Id`: identifier
- `Description`: LocalizedString
- `Chance`: Double
- `MinimumMonsterLevel`: Byte?
- `MaximumMonsterLevel`: Byte?
- `Monster`: -> MonsterDefinition
- `ItemLevel`: Byte?
- `ItemType`: SpecialItemType (None, Ancient, Excellent, RandomItem, SocketItem, Money, Jewel)
- `ExcellentOptionsAddChance`: Single?
- `ExcellentOptionsMaximumOptionsPerItem`: Int32?
- `SocketCountTable`: -> WeightedValueTable
- `PossibleItems`: [-> ItemDefinition]

### Skill.json

- `Id`: identifier
- `Number`: Int16
- `Name`: LocalizedString
- `AttackDamage`: Int32
- `Requirements`: owns [-> AttributeRequirement]
- `ConsumeRequirements`: owns [-> AttributeRequirement]
- `AttributeRelationships`: owns [-> AttributeRelationship]
- `Range`: Int16
- `DamageType`: DamageType (Physical, Wizardry, Curse, Fenrir, None)
- `SkillType`: SkillType (DirectHit, CastleSiegeSpecial, CastleSiegeSkill, AreaSkillAutomaticHits, AreaSkillExplicitHits, AreaSkillExplicitTarget, Buff, Regeneration, PassiveBoost, SummonMonster, Other)
- `Target`: SkillTarget (Undefined, Explicit, ImplicitParty, ImplicitPlayersInRange, ImplicitNpcsInRange, ImplicitAllInRange, ExplicitWithImplicitInRange, ImplicitPlayer)
- `ImplicitTargetRange`: Int16
- `TargetRestriction`: SkillTargetRestriction (Undefined, Self, Party, Player)
- `MovesToTarget`: Boolean
- `MovesTarget`: Boolean
- `ElementalModifierTarget`: -> AttributeDefinition
- `SkipElementalModifier`: Boolean
- `MagicEffectDef`: -> MagicEffectDefinition
- `QualifiedCharacters`: [-> CharacterClass]
- `MasterDefinition`: owns -> MasterSkillDefinition
- `AreaSkillSettings`: owns -> AreaSkillSettings
- `NumberOfHitsPerAttack`: Int16

### CharacterClass.json

- `Id`: identifier
- `Number`: Byte
- `Name`: LocalizedString
- `IsActive`: Boolean
- `IntroducedIn`: GameVersion (Unknown, Version029, Version034, Version043, Version045, Version048, Version060, Version064, Version066, Version068, Version075, Version084, Version089c, Version094b, Version095d, Version095k, Version096y, Version097d, Version097p, Version097r, Version098r, Version099, Version099GPlus, Version100s, Season1, Season2, Season3Episode1, Season3Episode2, Season4Episode1, Season4Episode2, Season5Episode1, Season5Episode2, Season5Episode3, Season5Episode4, Season6Episode1, Season6Episode2, Season6Episode3)
- `CanGetCreated`: Boolean
- `LevelRequirementByCreation`: Int16
- `CreationAllowedFlag`: Byte
- `NextGenerationClass`: -> CharacterClass
- `IsMasterClass`: Boolean
- `LevelWarpRequirementReductionPercent`: Int32
- `FruitCalculation`: FruitCalculationStrategy (Default, MagicGladiator, DarkLord)
- `StatAttributes`: owns [-> StatAttributeDefinition]
- `AttributeCombinations`: owns [-> AttributeRelationship]
- `BaseAttributeValues`: owns [-> ConstValueAttribute]
- `HomeMap`: -> GameMapDefinition
- `ComboDefinition`: owns -> SkillComboDefinition

### ItemDefinition.json

- `Id`: identifier
- `Number`: Int16
- `ItemSlot`: -> ItemSlotType
- `StatProfile`: -> ItemStatProfile
- `ExcellentBonus`: Byte
- `ExcellentRaisesLevel`: Boolean
- `Width`: Byte
- `Height`: Byte
- `DropsFromMonsters`: Boolean
- `IsAmmunition`: Boolean
- `IsBoundToCharacter`: Boolean
- `IsQuestItem`: Boolean
- `StorageLimitPerCharacter`: Int32
- `IsTradable`: Boolean
- `IsDroppable`: Boolean
- `IsStorable`: Boolean
- `IsSellableToNpc`: Boolean
- `IsPersonalStoreSellable`: Boolean
- `IsRepairable`: Boolean
- `Name`: LocalizedString
- `IsActive`: Boolean
- `IntroducedIn`: GameVersion (Unknown, Version029, Version034, Version043, Version045, Version048, Version060, Version064, Version066, Version068, Version075, Version084, Version089c, Version094b, Version095d, Version095k, Version096y, Version097d, Version097p, Version097r, Version098r, Version099, Version099GPlus, Version100s, Season1, Season2, Season3Episode1, Season3Episode2, Season4Episode1, Season4Episode2, Season5Episode1, Season5Episode2, Season5Episode3, Season5Episode4, Season6Episode1, Season6Episode2, Season6Episode3)
- `DropLevel`: Byte
- `MaximumDropLevel`: Byte?
- `MaximumItemLevel`: Byte
- `Durability`: Byte
- `Group`: Byte
- `Value`: Int32
- `PriceDefinition`: -> ItemPriceDefinition
- `PetExperienceFormula`: String?
- `ConsumeEffect`: -> MagicEffectDefinition
- `MaximumSockets`: Int32
- `SocketCountTable`: -> WeightedValueTable
- `Skill`: -> Skill
- `QualifiedCharacters`: [-> CharacterClass]
- `PossibleItemSetGroups`: [-> ItemSetGroup]
- `PossibleItemOptions`: [-> ItemOptionDefinition]
- `Requirements`: owns [-> AttributeRequirement]
- `BasePowerUpAttributes`: owns [-> ItemBasePowerUpDefinition]
- `DropItems`: owns [-> ItemDropItemGroup]

### ItemLevelBonusTable.json

- `Id`: identifier
- `Name`: LocalizedString
- `Description`: LocalizedString
- `BonusPerLevel`: owns [-> LevelBonus]

### WeightedValueTable.json

- `Id`: identifier
- `Name`: LocalizedString
- `Description`: LocalizedString
- `Values`: owns [-> WeightedValue]

### ItemStatProfile.json

- `Id`: identifier
- `Name`: String
- `LevelPerItemLevel`: Int32?
- `ExcellentLevelAdd`: Int32?
- `StrengthPerOptionLevel`: Int32?
- `StatTerms`: owns [-> ItemStatTerms]
- `RequirementFormulas`: owns [-> ItemRequirementFormula]

### ItemPriceDefinition.json

- `Id`: identifier
- `Name`: LocalizedString
- `BasePriceFormula`: String?
- `PricePerLevel`: owns [-> ItemLevelPrice]
- `QuantityScaling`: ItemPriceQuantityScaling (None, PerPiece, ByFillRatio)
- `Modifiers`: ItemPriceModifiers (None, Skill, Luck, Option, WingOption, Excellent, All)
- `SellingPriceRounding`: ItemPriceRounding (Default, Tens)
- `CraftingReferencePrice`: Int64?

### ItemSlotType.json

- `Id`: identifier
- `Description`: LocalizedString
- `ItemSlots`: list of Int32

### ItemOptionDefinition.json

- `Id`: identifier
- `Name`: LocalizedString
- `AddsRandomly`: Boolean
- `AddChance`: Single
- `MaximumOptionsPerItem`: Int32
- `PossibleOptions`: owns [-> IncreasableItemOption]

### ItemOptionType.json

- `Id`: identifier
- `Name`: LocalizedString
- `Description`: LocalizedString
- `IsVisible`: Boolean

### ItemSetGroup.json

- `Id`: identifier
- `Name`: LocalizedString
- `AlwaysApplies`: Boolean
- `CountDistinct`: Boolean
- `MinimumItemCount`: Int32
- `SetLevel`: Int32
- `Options`: -> ItemOptionDefinition
- `Items`: owns [-> ItemOfItemSet]

### ItemOptionCombinationBonus.json

- `Id`: identifier
- `Description`: LocalizedString
- `Number`: Int32
- `AppliesMultipleTimes`: Boolean
- `Requirements`: owns [-> CombinationBonusRequirement]
- `Bonus`: owns -> PowerUpDefinition

### GameMapDefinition.json

- `Id`: identifier
- `Number`: Int16
- `Name`: LocalizedString
- `IsActive`: Boolean
- `IntroducedIn`: GameVersion (Unknown, Version029, Version034, Version043, Version045, Version048, Version060, Version064, Version066, Version068, Version075, Version084, Version089c, Version094b, Version095d, Version095k, Version096y, Version097d, Version097p, Version097r, Version098r, Version099, Version099GPlus, Version100s, Season1, Season2, Season3Episode1, Season3Episode2, Season4Episode1, Season4Episode2, Season5Episode1, Season5Episode2, Season5Episode3, Season5Episode4, Season6Episode1, Season6Episode2, Season6Episode3)
- `TerrainData`: bytes?
- `TerrainVariants`: owns [-> GameMapTerrainVariant]
- `MonsterSpawns`: owns [-> MonsterSpawnArea]
- `EnterGates`: owns [-> EnterGate]
- `ExpMultiplier`: Double
- `Discriminator`: Int32
- `SafezoneMap`: -> GameMapDefinition!
- `BattleZone`: owns -> BattleZoneDefinition
- `ExitGates`: owns [-> ExitGate]
- `DropItemGroups`: [-> DropItemGroup]
- `MapRequirements`: owns [-> AttributeRequirement]
- `CharacterPowerUpDefinitions`: owns [-> PowerUpDefinition]

### MonsterDefinition.json

- `Id`: identifier
- `Number`: Int16
- `Designation`: LocalizedString
- `IsActive`: Boolean
- `IntroducedIn`: GameVersion (Unknown, Version029, Version034, Version043, Version045, Version048, Version060, Version064, Version066, Version068, Version075, Version084, Version089c, Version094b, Version095d, Version095k, Version096y, Version097d, Version097p, Version097r, Version098r, Version099, Version099GPlus, Version100s, Season1, Season2, Season3Episode1, Season3Episode2, Season4Episode1, Season4Episode2, Season5Episode1, Season5Episode2, Season5Episode3, Season5Episode4, Season6Episode1, Season6Episode2, Season6Episode3)
- `MoveRange`: Byte
- `AttackRange`: Byte
- `ViewRange`: Int16
- `MoveDelay`: TimeSpan
- `AttackDelay`: TimeSpan
- `RespawnDelay`: TimeSpan
- `Attribute`: Byte
- `NumberOfMaximumItemDrops`: Int32
- `NpcWindow`: NpcWindow (Undefined, Merchant, Merchant1, Storage, VaultStorage, ChaosMachine, DevilSquare, BloodCastle, PetTrainer, Lahap, CastleSeniorNPC, ElphisRefinery, RefineStoneMaking, RemoveJohOption, IllusionTemple, ChaosCardCombination, CherryBlossomBranchesAssembly, SeedMaster, SeedResearcher, StatReInitializer, DelgadoLuckyCoinRegistration, DoorkeeperTitusDuelWatch, LugardDoppelgangerEntry, JerintGaionEvententry, JuliaWarpMarketServer, GuildMaster, CombineLuckyItem, NpcDialog, LegacyQuest, CastleSiegeGateNpc, CastleSiegeLeverNpc, CastleSiegeGuardsman)
- `ObjectKind`: NpcObjectKind (Monster, PassiveNpc, Guard, Trap, Gate, Statue, SoccerBall, Destructible)
- `IntelligenceTypeName`: String?
- `AttackSkill`: -> Skill
- `MerchantStore`: owns -> ItemStorage
- `ItemCraftings`: owns [-> ItemCrafting]
- `DropItemGroups`: [-> DropItemGroup]
- `Attributes`: owns [-> MonsterAttribute]
- `Quests`: owns [-> QuestDefinition]
- `Buffs`: owns [-> Buff]

### AttributeDefinition.json

- `Id`: identifier
- `Designation`: String?
- `Description`: String?
- `MaximumValue`: Single?

### MagicEffectDefinition.json

- `Id`: identifier
- `Number`: Int16
- `Name`: LocalizedString
- `SubType`: Byte
- `InformObservers`: Boolean
- `StopByDeath`: Boolean
- `SendDuration`: Boolean
- `DurationDependsOnTargetLevel`: Boolean
- `MonsterTargetLevelDivisor`: Single
- `PlayerTargetLevelDivisor`: Single
- `Chance`: owns -> PowerUpDefinitionValue
- `ChancePvp`: owns -> PowerUpDefinitionValue
- `Duration`: owns -> PowerUpDefinitionValue
- `DurationPvp`: owns -> PowerUpDefinitionValue
- `PowerUpDefinitions`: owns [-> PowerUpDefinition]
- `PowerUpDefinitionsPvp`: owns [-> PowerUpDefinition]

### MasterSkillRoot.json

- `Id`: identifier
- `Name`: LocalizedString

### AttributeRelationship.json

- `Id`: identifier
- `TargetAttribute`: -> AttributeDefinition
- `InputAttribute`: -> AttributeDefinition
- `OperandAttribute`: -> AttributeDefinition
- `InputOperator`: InputOperator (Multiply, Add, Exponentiate, ExponentiateByAttribute, Maximum, Minimum)
- `InputOperand`: Single
- `AggregateType`: AggregateType (AddRaw, Multiplicate, AddFinal, Maximum)

### ConstValueAttribute.json

- `Id`: identifier
- `Definition`: -> AttributeDefinition
- `Value`: Single
- `AggregateType`: AggregateType (AddRaw, Multiplicate, AddFinal, Maximum)

### MiniGameDefinition.json

- `Id`: identifier
- `Type`: MiniGameType (Undefined, DevilSquare, BloodCastle, ChaosCastle, IllusionTemple, Doppelganger, Kanturu, ImperialGuardian)
- `Name`: LocalizedString
- `IsActive`: Boolean
- `IntroducedIn`: GameVersion (Unknown, Version029, Version034, Version043, Version045, Version048, Version060, Version064, Version066, Version068, Version075, Version084, Version089c, Version094b, Version095d, Version095k, Version096y, Version097d, Version097p, Version097r, Version098r, Version099, Version099GPlus, Version100s, Season1, Season2, Season3Episode1, Season3Episode2, Season4Episode1, Season4Episode2, Season5Episode1, Season5Episode2, Season5Episode3, Season5Episode4, Season6Episode1, Season6Episode2, Season6Episode3)
- `Description`: LocalizedString
- `GameLevel`: Byte
- `MapCreationPolicy`: MiniGameMapCreationPolicy (OnePerParty, OnePerPlayer, Shared)
- `EnterDuration`: TimeSpan
- `GameDuration`: TimeSpan
- `ExitDuration`: TimeSpan
- `MaximumPlayerCount`: Int32
- `MinimumPlayerCount`: Int32
- `SaveRankingStatistics`: Boolean
- `RequiresMasterClass`: Boolean
- `MinimumCharacterLevel`: Int32
- `MaximumCharacterLevel`: Int32
- `MinimumSpecialCharacterLevel`: Int32
- `MaximumSpecialCharacterLevel`: Int32
- `TicketItemLevel`: Int32
- `EntranceFee`: Int32
- `ArePlayerKillersAllowedToEnter`: Boolean
- `AllowParty`: Boolean
- `Entrance`: -> ExitGate!
- `TicketItem`: -> ItemDefinition
- `FreeTicketItem`: -> ItemDefinition
- `Rewards`: owns [-> MiniGameReward]
- `SpawnWaves`: owns [-> MiniGameSpawnWave]
- `ChangeEvents`: owns [-> MiniGameChangeEvent]

### CastleSiegeConfiguration.json

- `Id`: identifier
- `Enabled`: Boolean
- `CrownHoldTimeSeconds`: Int32
- `RegisterMinLevel`: Int32
- `RegisterMinMembers`: Int32
- `SignOfLordItemDefinition`: -> ItemDefinition
- `SignOfLordItemLevel`: Byte
- `ParticipantRewardMinSeconds`: Int32
- `MaxAttackingGuilds`: Int32
- `GuildScoreCastleSiege`: Int32
- `GuildScoreCastleSiegeMembers`: Int32
- `GateBuyPrice`: Int32
- `StatueBuyPrice`: Int32
- `GateRepairCostPerHealthPoint`: Int32
- `StatueRepairCostPerHealthPoint`: Int32
- `RepairCostPerUpgradeLevel`: Int32
- `CastleSiegeMapDefinition`: -> GameMapDefinition
- `LandOfTrialsMapDefinition`: -> GameMapDefinition
- `RewardItemDefinition`: -> ItemDefinition
- `LordsMixEnabled`: Boolean
- `LordsMixLimit`: Int32
- `LordsMixLimitPeriod`: LordsMixLimitPeriod (Day, SiegeCycle)
- `StateSchedule`: owns [-> CastleSiegeStateScheduleEntry]
- `NpcDefinitions`: owns [-> CastleSiegeNpcDefinition]
- `GateDefenseUpgrades`: owns [-> CastleSiegeUpgradeDefinition]
- `GateLifeUpgrades`: owns [-> CastleSiegeUpgradeDefinition]
- `StatueDefenseUpgrades`: owns [-> CastleSiegeUpgradeDefinition]
- `StatueLifeUpgrades`: owns [-> CastleSiegeUpgradeDefinition]
- `StatueRegenUpgrades`: owns [-> CastleSiegeUpgradeDefinition]
- `AttackMachineZones`: owns [-> CastleSiegeZoneDefinition]
- `DefenseMachineZones`: owns [-> CastleSiegeZoneDefinition]
- `DefenseRespawnArea`: owns -> CastleSiegeZoneDefinition
- `AttackRespawnArea`: owns -> CastleSiegeZoneDefinition

### CashShopConfiguration.json

- `Id`: identifier
- `ScriptSaleZone`: Int16
- `ScriptYear`: Int16
- `ScriptYearId`: Int16
- `BannerSaleZone`: Int16
- `BannerYear`: Int16
- `BannerYearId`: Int16
- `Packages`: owns [-> CashShopPackage]

### ExitGate.json

- `Id`: identifier
- `Direction`: Direction (Undefined, West, SouthWest, South, SouthEast, East, NorthEast, North, NorthWest)
- `IsSpawnGate`: Boolean
- `X1`: Byte
- `Y1`: Byte
- `X2`: Byte
- `Y2`: Byte

### DuelArea.json

- `Id`: identifier
- `Index`: Int16
- `FirstPlayerGate`: -> ExitGate
- `SecondPlayerGate`: -> ExitGate
- `SpectatorsGate`: -> ExitGate

### AttributeRequirement.json

- `Id`: identifier
- `Attribute`: -> AttributeDefinition!
- `MinimumValue`: Int32
- `MinimumItemLevel`: Byte?

### MasterSkillDefinition.json

- `Id`: identifier
- `Root`: -> MasterSkillRoot!
- `RequiredMasterSkills`: [-> Skill]
- `Rank`: Byte
- `MaximumLevel`: Byte
- `MinimumLevel`: Byte
- `ValueFormula`: String
- `DisplayValueFormula`: String
- `TargetAttribute`: -> AttributeDefinition
- `Aggregation`: AggregateType (AddRaw, Multiplicate, AddFinal, Maximum)
- `PassivePowerUps`: owns [-> PowerUpDefinition]
- `ReplacedSkill`: -> Skill
- `ExtendsDuration`: Boolean

### AreaSkillSettings.json

- `Id`: identifier
- `UseFrustumFilter`: Boolean
- `FrustumStartWidth`: Single
- `FrustumEndWidth`: Single
- `FrustumDistance`: Single
- `UseTargetAreaFilter`: Boolean
- `TargetAreaDiameter`: Single
- `UseDeferredHits`: Boolean
- `DelayPerOneDistance`: TimeSpan
- `DelayBetweenHits`: TimeSpan
- `MinimumNumberOfHitsPerTarget`: Int32
- `MaximumNumberOfHitsPerTarget`: Int32
- `MinimumNumberOfHitsPerAttack`: Int32
- `MaximumNumberOfHitsPerAttack`: Int32
- `HitChancePerDistanceMultiplier`: Single
- `ProjectileCount`: Int32
- `EffectRange`: Int32

### StatAttributeDefinition.json

- `Id`: identifier
- `Attribute`: -> AttributeDefinition
- `BaseValue`: Single
- `IncreasableByPlayer`: Boolean

### SkillComboDefinition.json

- `Id`: identifier
- `Name`: LocalizedString
- `MaximumCompletionTime`: TimeSpan
- `Steps`: owns [-> SkillComboStep]

### ItemBasePowerUpDefinition.json

- `Id`: identifier
- `TargetAttribute`: -> AttributeDefinition
- `BonusPerLevelTable`: -> ItemLevelBonusTable
- `BaseValue`: Single
- `AggregateType`: AggregateType (AddRaw, Multiplicate, AddFinal, Maximum)

### ItemDropItemGroup.json

- `Id`: identifier
- `SourceItemLevel`: Byte
- `MoneyAmount`: Int32
- `MinimumLevel`: Byte
- `MaximumLevel`: Byte
- `RequiredCharacterLevel`: Int16
- `DropEffect`: ItemDropEffect (Undefined, Fireworks, ChristmasFireworks, FanfareSound, Swirl)
- `Description`: LocalizedString
- `Chance`: Double
- `MinimumMonsterLevel`: Byte?
- `MaximumMonsterLevel`: Byte?
- `Monster`: -> MonsterDefinition
- `ItemLevel`: Byte?
- `ItemType`: SpecialItemType (None, Ancient, Excellent, RandomItem, SocketItem, Money, Jewel)
- `ExcellentOptionsAddChance`: Single?
- `ExcellentOptionsMaximumOptionsPerItem`: Int32?
- `SocketCountTable`: -> WeightedValueTable
- `PossibleItems`: [-> ItemDefinition]

### LevelBonus.json

- `Id`: identifier
- `Level`: Int32
- `AdditionalValue`: Single

### WeightedValue.json

- `Id`: identifier
- `Value`: Int32
- `Weight`: Double

### ItemStatTerms.json

- `Id`: identifier
- `Attribute`: -> AttributeDefinition
- `TableState`: ItemStatTermState (NotWritten, None, Values)
- `Table`: -> ItemLevelBonusTable
- `ExcellentState`: ItemStatTermState (NotWritten, None, Values)
- `ExcellentTimes`: Int32
- `ExcellentAdd`: Int32
- `ExcellentDropLevelDivisor`: Int32
- `AncientState`: ItemStatTermState (NotWritten, None, Values)
- `AncientTimes`: Int32
- `AncientAdd`: Int32
- `AncientDropLevelDivisor`: Int32
- `AncientAfterLevelBonus`: Boolean
- `PerLevelAfterHalving`: Int32?

### ItemRequirementFormula.json

- `Id`: identifier
- `Attribute`: -> AttributeDefinition
- `KeepBase`: Boolean
- `Add`: Int32
- `LevelWeight`: Int32
- `Percent`: Int32
- `LevelRequirementBasis`: Boolean

### ItemLevelPrice.json

- `Id`: identifier
- `Level`: Int32
- `Price`: Int64

### IncreasableItemOption.json

- `Id`: identifier
- `LevelType`: LevelType (OptionLevel, ItemLevel)
- `Weight`: Byte
- `LevelDependentOptions`: owns [-> ItemOptionOfLevel]
- `Number`: Int32
- `SubOptionType`: Int32
- `OptionType`: -> ItemOptionType
- `PowerUpDefinition`: owns -> PowerUpDefinition

### ItemOfItemSet.json

- `Id`: identifier
- `AncientSetDiscriminator`: Int32
- `ItemDefinition`: -> ItemDefinition
- `BonusOption`: -> IncreasableItemOption

### CombinationBonusRequirement.json

- `Id`: identifier
- `OptionType`: -> ItemOptionType
- `SubOptionType`: Int32
- `MinimumCount`: Int32

### PowerUpDefinition.json

- `Id`: identifier
- `TargetAttribute`: -> AttributeDefinition
- `Boost`: owns -> PowerUpDefinitionValue

### GameMapTerrainVariant.json

- `Id`: identifier
- `Number`: Int16
- `Description`: String
- `TerrainData`: bytes?

### MonsterSpawnArea.json

- `Id`: identifier
- `MonsterDefinition`: -> MonsterDefinition
- `X1`: Byte
- `Y1`: Byte
- `X2`: Byte
- `Y2`: Byte
- `Direction`: Direction (Undefined, West, SouthWest, South, SouthEast, East, NorthEast, North, NorthWest)
- `Quantity`: Int16
- `SpawnTrigger`: SpawnTrigger (Automatic, AutomaticDuringEvent, OnceAtEventStart, AutomaticDuringWave, OnceAtWaveStart, ManuallyForEvent, Wandering)
- `WaveNumber`: Byte
- `MaximumHealthOverride`: Int32?

### EnterGate.json

- `Id`: identifier
- `TargetGate`: -> ExitGate!
- `LevelRequirement`: Int16
- `Number`: Int16
- `X1`: Byte
- `Y1`: Byte
- `X2`: Byte
- `Y2`: Byte

### BattleZoneDefinition.json

- `Id`: identifier
- `Type`: BattleType (Normal, Soccer)
- `LeftTeamSpawnPointX`: Byte?
- `LeftTeamSpawnPointY`: Byte
- `RightTeamSpawnPointX`: Byte?
- `RightTeamSpawnPointY`: Byte
- `Ground`: owns -> Rectangle
- `LeftGoal`: owns -> Rectangle
- `RightGoal`: owns -> Rectangle

### ItemStorage.json

- `Id`: identifier
- `Items`: owns [-> Item]
- `Money`: Int32

### ItemCrafting.json

- `Id`: identifier
- `Number`: Byte
- `Name`: LocalizedString
- `ItemCraftingHandlerClassName`: String
- `IntroducedIn`: GameVersion (Unknown, Version029, Version034, Version043, Version045, Version048, Version060, Version064, Version066, Version068, Version075, Version084, Version089c, Version094b, Version095d, Version095k, Version096y, Version097d, Version097p, Version097r, Version098r, Version099, Version099GPlus, Version100s, Season1, Season2, Season3Episode1, Season3Episode2, Season4Episode1, Season4Episode2, Season5Episode1, Season5Episode2, Season5Episode3, Season5Episode4, Season6Episode1, Season6Episode2, Season6Episode3)
- `SimpleCraftingSettings`: owns -> SimpleCraftingSettings

### MonsterAttribute.json

- `Id`: identifier
- `AttributeDefinition`: -> AttributeDefinition
- `Value`: Single

### QuestDefinition.json

- `Id`: identifier
- `QuestGiver`: -> MonsterDefinition
- `Name`: LocalizedString
- `Group`: Int16
- `Number`: Int16
- `StartingNumber`: Int16
- `RefuseNumber`: Int16
- `Repeatable`: Boolean
- `RequiresClientAction`: Boolean
- `RequiredStartMoney`: Int32
- `MinimumCharacterLevel`: Int32
- `MaximumCharacterLevel`: Int32
- `QualifiedCharacter`: -> CharacterClass
- `RequiredMonsterKills`: owns [-> QuestMonsterKillRequirement]
- `RequiredItems`: owns [-> QuestItemRequirement]
- `Rewards`: owns [-> QuestReward]

### Buff.json

- `Id`: identifier
- `MagicEffectDefinition`: -> MagicEffectDefinition
- `MinimumLevel`: Int32?
- `MaximumLevel`: Int32?

### PowerUpDefinitionValue.json

- `Id`: identifier
- `ConstantValue`: value and kind of addition
- `RelatedValues`: owns [-> AttributeRelationship]
- `MaximumValue`: Single?

### MiniGameReward.json

- `Id`: identifier
- `Rank`: Int32?
- `RewardType`: MiniGameRewardType (Undefined, Money, Experience, ExperiencePerRemainingSeconds, Item, ItemDrop, Score)
- `RewardAmount`: Int32
- `RequiredSuccess`: MiniGameSuccessFlags (None, Winner, WinningParty, WinnerOrInWinningParty, Loser, Alive, Dead, WinnerExists, WinnerNotExists)
- `ItemReward`: -> DropItemGroup
- `RequiredKill`: -> MonsterDefinition

### MiniGameSpawnWave.json

- `Id`: identifier
- `WaveNumber`: Byte
- `Description`: LocalizedString
- `Message`: LocalizedString
- `StartTime`: TimeSpan
- `EndTime`: TimeSpan

### MiniGameChangeEvent.json

- `Id`: identifier
- `Index`: Int32
- `Description`: LocalizedString
- `Message`: LocalizedString
- `Target`: KillTarget (AnyObject, AnyMonster, Specific)
- `MinimumTargetLevel`: Int16?
- `NumberOfKills`: Int16
- `MultiplyKillsByPlayers`: Boolean
- `TargetDefinition`: -> MonsterDefinition
- `SpawnArea`: owns -> MonsterSpawnArea
- `TerrainChanges`: owns [-> MiniGameTerrainChange]

### CastleSiegeStateScheduleEntry.json

- `Id`: identifier
- `State`: CastleSiegeState (Idle1, RegisterGuild, Idle2, RegisterMark, Idle3, Notify, Ready, Start, End, EndCycle)
- `DayOfWeek`: DayOfWeek (Sunday, Monday, Tuesday, Wednesday, Thursday, Friday, Saturday)
- `Hour`: Byte
- `Minute`: Byte

### CastleSiegeNpcDefinition.json

- `Id`: identifier
- `MonsterDefinition`: -> MonsterDefinition
- `InstanceId`: Byte
- `IsPersistedToDatabase`: Boolean
- `DefaultSide`: CastleSiegeJoinSide (None, Defense, Attack1, Attack2, Attack3)
- `SpawnX`: Byte
- `SpawnY`: Byte
- `Direction`: Direction (Undefined, West, SouthWest, South, SouthEast, East, NorthEast, North, NorthWest)

### CastleSiegeUpgradeDefinition.json

- `Id`: identifier
- `Level`: Byte
- `RequiredJewelOfGuardianCount`: Int32
- `RequiredZen`: Int32
- `Value`: Int32

### CastleSiegeZoneDefinition.json

- `Id`: identifier
- `X1`: Byte
- `Y1`: Byte
- `X2`: Byte
- `Y2`: Byte

### CashShopPackage.json

- `Id`: identifier
- `PackageSequence`: Int32
- `Name`: LocalizedString
- `Price`: Int32
- `CoinType`: CashShopCoinType (WCoinC, WCoinP, GoblinPoints)
- `IsForSale`: Boolean
- `IsGiftable`: Boolean
- `IsBundle`: Boolean
- `Products`: owns [-> CashShopProduct]

### SkillComboStep.json

- `Id`: identifier
- `Order`: Int32
- `IsFinalStep`: Boolean
- `Skill`: -> Skill

### ItemOptionOfLevel.json

- `Id`: identifier
- `Level`: Int32
- `RequiredItemLevel`: Int32
- `PowerUpDefinition`: owns -> PowerUpDefinition

### Rectangle.json

- `Id`: identifier
- `X1`: Byte
- `Y1`: Byte
- `X2`: Byte
- `Y2`: Byte

### Item.json

- `Id`: identifier
- `ItemSlot`: Byte
- `Definition`: -> ItemDefinition!
- `Durability`: Double
- `Level`: Byte
- `HasSkill`: Boolean
- `ItemOptions`: owns [-> ItemOptionLink]
- `ItemSetGroups`: [-> ItemOfItemSet]
- `SocketCount`: Int32
- `StorePrice`: Int32?
- `StorePriceItemDefinition`: -> ItemDefinition
- `StorePriceCoinType`: CashShopCoinType (WCoinC, WCoinP, GoblinPoints)?
- `PetExperience`: Int32
- `Serial`: Guid?
- `PentagramElement`: Byte
- `PentagramErrtels`: String?
- `ExpiresAtUtc`: DateTime?

### SimpleCraftingSettings.json

- `Id`: identifier
- `Money`: Int32
- `MoneyPerFinalSuccessPercentage`: Int32
- `NpcPriceDivisor`: Int32
- `SuccessPercent`: Byte
- `MaximumSuccessPercent`: Byte
- `MultipleAllowed`: Boolean
- `RequiredItems`: owns [-> ItemCraftingRequiredItem]
- `ResultItems`: owns [-> ItemCraftingResultItem]
- `ResultItemSelect`: ResultItemSelection (Any, All)
- `SuccessPercentageAdditionForLuck`: Int32
- `SuccessPercentageAdditionForExcellentItem`: Int32
- `SuccessPercentageAdditionForAncientItem`: Int32
- `SuccessPercentageAdditionForGuardianItem`: Int32
- `SuccessPercentageAdditionForSocketItem`: Int32
- `ResultItemLuckOptionChance`: Byte
- `ResultItemSkillChance`: Byte
- `ResultItemExcellentOptionChance`: Byte
- `ResultItemMaxExcOptionCount`: Byte
- `ResultItemLevelTable`: -> WeightedValueTable
- `ResultItemExcellentOptionCountTable`: -> WeightedValueTable
- `ResultItemSocketCountTable`: -> WeightedValueTable

### QuestMonsterKillRequirement.json

- `Id`: identifier
- `Monster`: -> MonsterDefinition!
- `MinimumNumber`: Int32

### QuestItemRequirement.json

- `Id`: identifier
- `Item`: -> ItemDefinition!
- `DropItemGroup`: -> DropItemGroup
- `MinimumNumber`: Int32

### QuestReward.json

- `Id`: identifier
- `RewardType`: QuestRewardType (Undefined, Experience, Money, Item, GensAttribution, LevelUpPoints, CharacterEvolutionFirstToSecond, CharacterEvolutionSecondToThird, Attribute, Skill)
- `Value`: Int32
- `ItemReward`: owns -> Item
- `AttributeReward`: -> AttributeDefinition
- `SkillReward`: -> Skill

### MiniGameTerrainChange.json

- `Id`: identifier
- `TerrainAttribute`: TerrainAttributeType (Safezone, Character, Blocked, NoGround, Water)
- `SetTerrainAttribute`: Boolean
- `IsClientUpdateRequired`: Boolean
- `StartX`: Byte
- `StartY`: Byte
- `EndX`: Byte
- `EndY`: Byte

### CashShopProduct.json

- `Id`: identifier
- `ProductSequence`: Int32
- `PriceSequence`: Int32
- `Price`: Int32
- `ItemDefinition`: -> ItemDefinition
- `ItemLevel`: Byte
- `Quantity`: Int32
- `Duration`: TimeSpan

### ItemOptionLink.json

- `Id`: identifier
- `ItemOption`: -> IncreasableItemOption!
- `Level`: Int32
- `Index`: Int32

### ItemCraftingRequiredItem.json

- `Id`: identifier
- `PossibleItems`: [-> ItemDefinition]
- `MinimumItemLevel`: Byte
- `MaximumItemLevel`: Byte
- `RequiredItemOptions`: [-> ItemOptionType]
- `MinimumAmount`: Byte
- `MaximumAmount`: Byte
- `SuccessResult`: MixResult (Disappear, StaysAsIs, ChaosWeaponAndFirstWingsDowngradedRandom, ThirdWingsDowngradedRandom, DisappearAndProtectReferencedItems, LevelLowered)
- `FailResult`: MixResult (Disappear, StaysAsIs, ChaosWeaponAndFirstWingsDowngradedRandom, ThirdWingsDowngradedRandom, DisappearAndProtectReferencedItems, LevelLowered)
- `LevelAfterFail`: Byte
- `NpcPriceDivisor`: Int32
- `AddPercentage`: Byte
- `Reference`: Byte

### ItemCraftingResultItem.json

- `Id`: identifier
- `ItemDefinition`: -> ItemDefinition
- `RandomMinimumLevel`: Byte
- `RandomMaximumLevel`: Byte
- `Durability`: Byte?
- `Reference`: Byte
- `AddLevel`: Byte
- `ExcellentOptionChance`: Int16?

## Accounts for tests, in the folder `accounts`. References which aren't owned point to rows of the game

### Account.json

- `Id`: identifier
- `LoginName`: String
- `LanguageIsoCode`: String
- `ChatBanUntil`: DateTime?
- `UnlockedCharacterClasses`: [-> CharacterClass]
- `RegistrationDate`: DateTime
- `State`: AccountState (Normal, Spectator, GameMaster, GameMasterInvisible, Banned, TemporarilyBanned)
- `TimeZone`: Int16
- `Vault`: owns -> ItemStorage
- `IsVaultExtended`: Boolean
- `WCoinC`: Int32
- `WCoinP`: Int32
- `GoblinPoints`: Int32
- `IsTemplate`: Boolean
- `IsBot`: Boolean
- `IsNetworkObservationActive`: Boolean
- `Characters`: owns [-> Character]
- `Attributes`: owns [-> StatAttribute]
- `AttributeGrants`: owns [-> AccountAttributeGrant]

### ItemStorage.json

- `Id`: identifier
- `Items`: owns [-> Item]
- `Money`: Int32

### Character.json

- `Id`: identifier
- `Name`: String
- `CharacterClass`: -> CharacterClass!
- `CharacterSlot`: Byte
- `CreateDate`: DateTime
- `Experience`: Int64
- `MasterExperience`: Int64
- `LevelUpPoints`: Int32
- `MasterLevelUpPoints`: Int32
- `CurrentMap`: -> GameMapDefinition!
- `PositionX`: Byte
- `PositionY`: Byte
- `PlayerKillCount`: Int32
- `StateRemainingSeconds`: Int32
- `State`: HeroState (New, Hero, LightHero, Normal, PlayerKillWarning, PlayerKiller1stStage, PlayerKiller2ndStage)
- `CharacterStatus`: CharacterStatus (Normal, Banned, GameMaster)
- `Pose`: CharacterPose (Standing, Sitting, Leaning, Hanging)
- `UsedFruitPoints`: Int32
- `UsedNegFruitPoints`: Int32
- `InventoryExtensions`: Int32
- `KeyConfiguration`: bytes?
- `MuHelperConfiguration`: bytes?
- `StoreName`: String?
- `IsStoreOpened`: Boolean
- `Attributes`: owns [-> StatAttribute]
- `LearnedSkills`: owns [-> SkillEntry]
- `Inventory`: owns -> ItemStorage
- `DropItemGroups`: [-> DropItemGroup]
- `QuestStates`: owns [-> CharacterQuestState]
- `TimedEffects`: owns [-> CharacterTimedEffect]

### StatAttribute.json

- `Id`: identifier
- `Value`: Single
- `Definition`: -> AttributeDefinition

### AccountAttributeGrant.json

- `Id`: identifier
- `Attribute`: -> AttributeDefinition!
- `Value`: Single
- `ValidUntil`: DateTime?

### Item.json

- `Id`: identifier
- `ItemSlot`: Byte
- `Definition`: -> ItemDefinition!
- `Durability`: Double
- `Level`: Byte
- `HasSkill`: Boolean
- `ItemOptions`: owns [-> ItemOptionLink]
- `ItemSetGroups`: [-> ItemOfItemSet]
- `SocketCount`: Int32
- `StorePrice`: Int32?
- `StorePriceItemDefinition`: -> ItemDefinition
- `StorePriceCoinType`: CashShopCoinType (WCoinC, WCoinP, GoblinPoints)?
- `PetExperience`: Int32
- `Serial`: Guid?
- `PentagramElement`: Byte
- `PentagramErrtels`: String?
- `ExpiresAtUtc`: DateTime?

### SkillEntry.json

- `Id`: identifier
- `Skill`: -> Skill!
- `Level`: Int32

### CharacterQuestState.json

- `Id`: identifier
- `Group`: Int16
- `ClientActionPerformed`: Boolean
- `FinishedQuestNumbers`: String?
- `LastFinishedQuest`: -> QuestDefinition
- `ActiveQuest`: -> QuestDefinition
- `RequirementStates`: owns [-> QuestMonsterKillRequirementState]

### CharacterTimedEffect.json

- `Id`: identifier
- `EffectNumber`: Int16
- `ExpiresAtUtc`: DateTime
- `Value`: Single
- `IsPurchased`: Boolean

### ItemOptionLink.json

- `Id`: identifier
- `ItemOption`: -> IncreasableItemOption!
- `Level`: Int32
- `Index`: Int32

### QuestMonsterKillRequirementState.json

- `Id`: identifier
- `Requirement`: -> QuestMonsterKillRequirement
- `KillCount`: Int32
