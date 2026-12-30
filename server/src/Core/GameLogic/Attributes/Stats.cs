// <copyright file="Stats.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Attributes;

using HNMO.AttributeSystem;

#pragma warning disable SA1600 // The name and the description in each definition say all that is known.

/// <summary>
/// The attributes of characters, monsters and items. Their ids never change.
/// </summary>
public static class Stats
{
    public static AttributeDefinition BaseStrength { get; } = new(new Guid("123282fe-fead-448e-ad2c-baece939b4b1"), "Base Strength", "The base strength of the character.");

    public static AttributeDefinition TotalStrength { get; } = new(new Guid("f59709a3-44b0-4147-aaeb-e90cec251641"), "Total Strength", "The total strength of the character, which contains the base strength and additional strength powerups");

    public static AttributeDefinition TotalStrengthRequirementValue { get; } = new(new Guid("7bc30a84-5fde-490b-81a4-ffecb41ca901"), "Total Strength Requirement Value", "The total strength requirement value of an item, which is used to calculate the required total strength of a character to equip an item. The required total strength depends on the options, drop level and level of the item.");

    public static AttributeDefinition BaseAgility { get; } = new(new Guid("1ae9c014-e3cd-4703-bd05-1b65f5f94ceb"), "Base Agility", "The base agility of the character.");

    public static AttributeDefinition TotalAgility { get; } = new(new Guid("364f1207-00f8-485b-9f2c-74e04cb78c73"), "Total Agility", "The total agility of the character.");

    public static AttributeDefinition TotalAgilityRequirementValue { get; } = new(new Guid("dfe7a14f-bf1c-414f-8b77-b8fe6fd76a7d"), "Total Agility Requirement Value", "The total agility requirement value of an item, which is used to calculate the required total agility of a character to equip an item. The required total agility depends on the options, drop level and level of the item.");

    public static AttributeDefinition BaseVitality { get; } = new(new Guid("6ca5c3a6-b109-45a5-87a7-fdcb107b4982"), "Base Vitality", string.Empty);

    public static AttributeDefinition TotalVitality { get; } = new(new Guid("6a0076e4-69dc-42e7-a92b-c8711392ef82"), "Total Vitality", string.Empty);

    public static AttributeDefinition TotalVitalityRequirementValue { get; } = new(new Guid("b7b77ff8-1833-4739-98ee-0c2dd7344f56"), "Total Vitality Requirement Value", "The total vitality requirement value of an item, which is used to calculate the required total vitality of a character to equip an item. The required total vitality depends on the options, drop level and level of the item.");

    public static AttributeDefinition BaseEnergy { get; } = new(new Guid("01b0ef28-f7a0-46b5-97ba-2b624a54cd75"), "Base Energy", string.Empty);

    public static AttributeDefinition TotalEnergy { get; } = new(new Guid("12956b45-007c-453a-ae1f-36475b8cebbf"), "Total Energy", string.Empty);

    public static AttributeDefinition TotalEnergyRequirementValue { get; } = new(new Guid("5ef1fcd1-0c08-4087-bfce-c655bb121cdd"), "Total Energy Requirement Value", "The total energy requirement value of an item, which is used to calculate the required total energy of a character to equip an item. The required total energy depends on the options, drop level and level of the item.");

    public static AttributeDefinition BaseLeadership { get; } = new(new Guid("6af2c9df-3ae4-4721-8462-9a8ec7f56fe4"), "Base Leadership", string.Empty);

    public static AttributeDefinition TotalLeadership { get; } = new(new Guid("35e04272-63f3-4ebb-8fb5-ef2128ddb9f6"), "Total Leadership", string.Empty);

    public static AttributeDefinition TotalLeadershipRequirementValue { get; } = new(new Guid("e38a897e-ed6f-4c06-ae11-7caa7eaec5a9"), "Total Leadership Requirement Value", "The total leadership requirement value of an item, which is used to calculate the required total leadership of a character to equip an item. The required total leadership depends on the options, drop level and level of the item.");

    public static AttributeDefinition TotalStrengthAndAgility { get; } = new(new Guid("4dfa4e4a-d185-4bce-952c-5e78a92dc4af"), "Total Strength and Agility", string.Empty);

    public static AttributeDefinition Level { get; } = new(new Guid("560931ad-0901-4342-b7f4-fd2e2fcc0563"), "Level", "The level of the character.");

    public static AttributeDefinition PointsPerLevelUp { get; } = new(new Guid("48074bc6-ddc9-4264-8f1e-004d46d5b6ec"), "Points per Level up", "Defines the level up points per achieved level.");

    public static AttributeDefinition MasterPointsPerLevelUp { get; } = new(new Guid("e0c7d483-e7b2-4898-89c3-4c72e64a4418"), "Master points per master Level up", "Defines the master level up points per achieved master level.");

    public static AttributeDefinition ExperienceRate { get; } = new(new Guid("1ad454d4-bef9-416e-bc49-82a5b0277fc7"), "Experience Rate", "Defines the experience rate multiplier of a character. By default it's 1.0 and may be modified by seals or other stuff.");

    public static AttributeDefinition RandomExperienceMinMultiplier { get; } = new(new Guid("536bf8b0-d24b-4314-95b7-5d651f5892df"), "Random Experience Min Multiplier", "Defines the minimum multiplier for the randomized experience gain.");

    public static AttributeDefinition RandomExperienceMaxMultiplier { get; } = new(new Guid("74ce26c6-6d59-4420-af3f-457e138ae41c"), "Random Experience Max Multiplier", "Defines the maximum multiplier for the randomized experience gain.");

    public static AttributeDefinition BonusExperienceRate { get; } = new(new Guid("d48a9d05-533a-4556-9fc3-f71c8bec4b8e"), "Bonus Experience Rate", "The bonus experience rate which is added to the base experience rate multiplier.");

    public static AttributeDefinition MasterLevel { get; } = new(new Guid("70cd8c10-391a-4c51-9aa4-a854600e3a9f"), "Master Level", "The level of the character.");

    public static AttributeDefinition MasterExperienceRate { get; } = new(new Guid("e367a231-c8a4-4f92-b553-c665f98db1fc"), "Master Experience Rate", string.Empty);

    public static AttributeDefinition TotalLevel { get; } = new(new Guid("aab627f1-9150-4b03-8c51-48e4348b4e7d"), "Total Level", "The level plus the master level of the character.");

    public static AttributeDefinition Resets { get; } = new(new Guid("89a891a7-f9f9-4ab5-af36-12056e53a5f7"), "Resets", "Reset quantity of current character");

    public static AttributeDefinition RegisteredRenas { get; } = new(new Guid("45b1c2a3-3e4f-5a6b-7c8d-9e0f1a2b3c4d"), "Registered Renas", "Progress towards next item registration reward");

    public static AttributeDefinition TotalRegisteredRenas { get; } = new(new Guid("56c2d3b4-4f5a-6b7c-8d9e-0f1a2b3c4d5e"), "Total Registered Renas", "Total registered items (all-time counter)");

    public static AttributeDefinition MoneyAmountRate { get; } = new(new Guid("d84d1a5c-3a56-4cb9-8dd4-158afd4d1edb"), "Money Drop Amount Rate", "Defines a multiplier for the amount of a money drop.");

    public static AttributeDefinition DeathPenaltyProtection { get; } = new(new Guid("3ca30a73-e8c8-4201-9703-fb46e31e7fbd"), "Death Penalty Protection", "If it's greater than 0, the player doesn't lose experience or money when it's killed by a monster. It's set by the Talisman of Guardian.");

    public static AttributeDefinition ItemDurabilityProtection { get; } = new(new Guid("7232b55f-9680-41f7-98ac-3172e66fcabe"), "Item Durability Protection", "If it's greater than 0, the equipped items of the player, except pets, don't lose durability. It's set by the Talisman of Item Protection.");

    public static AttributeDefinition CurrentHealth { get; } = new(new Guid("20686ffd-7a96-4be2-9889-2a4dd9ff5a25"), "Current Health", string.Empty);

    public static AttributeDefinition MaximumHealth { get; } = new(new Guid("a6c39a5c-295f-415e-a314-5e9f9a748d27"), "Maximum Health", string.Empty);

    public static AttributeDefinition CurrentMana { get; } = new(new Guid("b3299ee6-3815-4e48-b620-95db78f8a142"), "Current Mana", string.Empty);

    public static AttributeDefinition MaximumMana { get; } = new(new Guid("17cb8826-0677-4c93-a0c9-c0e3d2da7d73"), "Maximum Mana", string.Empty);

    public static AttributeDefinition CurrentShield { get; } = new(new Guid("0e255161-8a3d-4367-bff0-efcd238c16fd"), "Current Shield", string.Empty);

    public static AttributeDefinition MaximumShield { get; } = new(new Guid("bc745471-6ec6-48bc-8c7a-c8aaca3a92d9"), "Maximum Shield", string.Empty);

    public static AttributeDefinition MaximumShieldTemp { get; } = new(new Guid("91321d76-f60e-41e1-948f-5b05d788c2bb"), "Maximum shield level pow intermediate", "Intermediate value for maximum shield");

    public static AttributeDefinition CurrentAbility { get; } = new(new Guid("39eb6747-0689-4bbf-b832-8936e00c5df6"), "Current Ability", string.Empty);

    public static AttributeDefinition MaximumAbility { get; } = new(new Guid("466bbbba-c1d8-45dc-8832-2eaa1130acfd"), "Maximum Ability", string.Empty);

    public static AttributeDefinition AttackRatePvm { get; } = new(new Guid("1129442a-e1c7-4240-8866-b781c2838c25"), "Attack Rate (PvM)", string.Empty);

    public static AttributeDefinition AttackRatePvp { get; } = new(new Guid("c39c1c4b-0f58-49fc-9c71-8a58d570c5d2"), "Attack Rate (PvP)", string.Empty);

    public static AttributeDefinition MinimumPhysBaseDmgByWeapon { get; } = new(new Guid("1ac59d93-6a52-4e88-8201-5f125a63b2a1"), "Minimum Physical Base Damage By Weapon", string.Empty);

    public static AttributeDefinition MaximumPhysBaseDmgByWeapon { get; } = new(new Guid("ec0d70be-839c-4bad-9fc5-1ad7438c75f8"), "Maximum Physical Base Damage By Weapon", string.Empty);

    public static AttributeDefinition MinPhysBaseDmgByRightWeapon { get; } = new(new Guid("99f42e8d-2c03-4d23-94f8-f920dcf032b4"), "Minimum Physical Base Damage By Right Weapon", string.Empty);

    public static AttributeDefinition MaxPhysBaseDmgByRightWeapon { get; } = new(new Guid("84f794ae-d7eb-4ac6-b56b-79d1e9ff3af4"), "Maximum Physical Base Damage By Right Weapon", string.Empty);

    public static AttributeDefinition MinimumPhysBaseDmg { get; } = new(new Guid("3e8d6a02-e973-4ae4-9df3-cddc3d3183b3"), "Minimum Physical Base Damage", string.Empty);

    public static AttributeDefinition MaximumPhysBaseDmg { get; } = new(new Guid("8a918ea2-893a-48b2-a684-3e71526ca71f"), "Maximum Physical Base Damage", string.Empty);

    public static AttributeDefinition PhysicalBaseDmg { get; } = new(new Guid("dd1e13e4-bffd-45b5-9b91-9080710324b2"), "Physical Base Damage (min and max)", string.Empty);

    public static AttributeDefinition MinimumWizBaseDmg { get; } = new(new Guid("65583a02-ab94-4a17-9b79-86ecc82dc835"), "Minimum Wizardry Base Damage", string.Empty);

    public static AttributeDefinition MaximumWizBaseDmg { get; } = new(new Guid("44b8236a-bf5b-4082-ba8b-5deda1458d33"), "Maximum Wizardry Base Damage", string.Empty);

    public static AttributeDefinition WizardryBaseDmg { get; } = new(new Guid("7f4f3646-33a6-40ac-8da6-29a0a0f46016"), "Wizardry Base Damage (min and max)", string.Empty);

    public static AttributeDefinition StaffRise { get; } = new(new Guid("db2f48fd-42ab-4204-b863-afee138a9d43"), "Staff Rise Percentage", string.Empty);

    public static AttributeDefinition ScepterRise { get; } = new(new Guid("fb374862-d360-4ff0-ab88-2c170e6a9f85"), "Scepter Rise Percentage", string.Empty);

    public static AttributeDefinition BookRise { get; } = new(new Guid("ad9c9ae0-ba76-4c99-9f53-ae8f1af6cad4"), "Book Rise Percentage", string.Empty);

    public static AttributeDefinition MinimumCurseBaseDmg { get; } = new(new Guid("b8ae2d6b-05ce-43a9-b2bb-3c32f288a043"), "Minimum Curse Base Damage", string.Empty);

    public static AttributeDefinition MaximumCurseBaseDmg { get; } = new(new Guid("5e7b5b56-bb4d-4645-9593-836fe86e80ea"), "Maximum Curse Base Damage", string.Empty);

    public static AttributeDefinition CurseBaseDmg { get; } = new(new Guid("60868001-6a67-408c-bfdb-320670a9a682"), "Curse Base Damage (min and max)", string.Empty);

    public static AttributeDefinition MinWizardryAndCurseDmgBonus { get; } = new(new Guid("7e32a2b5-54f2-4d95-9968-9de53100d3d4"), "Minimum Wizardry And Curse Base Damage Bonus (MST)", string.Empty);

    public static AttributeDefinition MaxWizardryAndCurseDmgBonus { get; } = new(new Guid("b4f6d819-3a7c-4e12-89b1-52c3e9f4a710"), "Maximum Wizardry And Curse Base Damage Bonus (MST)", string.Empty);

    public static AttributeDefinition WizardryAndCurseBaseDmgBonus { get; } = new(new Guid("a4f57534-4185-450d-93b1-0ce4246fe2d3"), "Wizardry And Curse Base Damage Bonus (min and max, MST)", string.Empty);

    public static AttributeDefinition FenrirBaseDmg { get; } = new(new Guid("96f47e70-5c85-4a92-b224-944a9359240e"), "Fenrir Base Damage", string.Empty);

    public static AttributeDefinition BaseDamageBonus { get; } = new(new Guid("bb6f0151-eab2-4a9d-bfe3-51e145f36c52"), "Base Damage Bonus (physical and wizardry, min and max)", "A bonus value which gets added to physical and wizardry base min and max damage values during the damage calculation.");

    public static AttributeDefinition BaseMinDamageBonus { get; } = new(new Guid("ace8cc0a-3288-491c-a49f-4b754a18ba1f"), "Base Min Damage Bonus (physical and wizardry)", "A bonus value which gets added to physical and wizardry base min damage values during the damage calculation.");

    public static AttributeDefinition BaseMaxDamageBonus { get; } = new(new Guid("7c9e419b-63b0-4237-b799-b80418693a61"), "Base Max Damage Bonus (physical and wizardry)", "A bonus value which gets added to physical and wizardry base max damage values during the damage calculation.");

    public static AttributeDefinition FinalDamageBonus { get; } = new(new Guid("88316aec-1d82-4103-bf09-ca6a3c0b177a"), "Late Damage Bonus (any type)", "A bonus value which gets added to the final damage value during the damage calculation.");

    public static AttributeDefinition SkillMultiplier { get; } = new(new Guid("d9fb3323-6df5-48f7-8253-fdbb5ef82114"), "Skill Damage Multiplier", string.Empty);

    public static AttributeDefinition VitalitySkillMultiplier { get; } = new(new Guid("5e987fb1-cecb-4703-b7c7-096aab915672"), "Vitality Skill Damage Multiplier", string.Empty);

    public static AttributeDefinition SkillDamageBonus { get; } = new(new Guid("b8b214b1-396b-4ca8-9a77-240aa70a989b"), "Skill Damage Bonus", "A bonus value which gets added to the damage calculation when the damage is calculated with a skill.");

    public static AttributeDefinition CriticalDamageBonus { get; } = new(new Guid("33f53519-16f3-44c2-9d36-432c36329c78"), "Critical Damage Bonus", "A bonus value which gets added to the damage calculation when the damage is calculated and critical damage applies.");

    public static AttributeDefinition ExcellentDamageBonus { get; } = new(new Guid("9cb8705a-398d-4158-bc60-d6adbed36a28"), "Excellent Damage Bonus", "A bonus value which gets added to the damage calculation when the damage is calculated and excellent damage applies.");

    public static AttributeDefinition AttackSpeedAny { get; } = new(new Guid("da08473f-df5b-444d-8651-9edb65797922"), "Attack Speed Any", "The any attack speed which contributes to both attack speed and magic speed.");

    public static AttributeDefinition AttackSpeed { get; } = new(new Guid("bacc1115-1e8b-4e62-b952-8f8ddb58a949"), "Attack Speed", string.Empty) { MaximumValue = 200f };

    public static AttributeDefinition AttackSpeedByWeapon { get; } = new(new Guid("45eeedee-c76b-40e6-a0bc-2b493e10b140"), "Attack Speed by Weapons", string.Empty);

    public static AttributeDefinition AreTwoWeaponsEquipped { get; } = new(new Guid("56da895d-bafd-4a5c-9864-b17ab8369998"), "Are two weapons equipped", string.Empty) { MaximumValue = 1f };

    public static AttributeDefinition EquippedWeaponCount { get; } = new(new Guid("15d6493f-549d-455f-9fff-a0d589fd7da2"), "Equipped Weapon Count", string.Empty);

    public static AttributeDefinition HasDoubleWield { get; } = new(new Guid("4ad0e3ca-526d-4dbf-ab65-87beb7a1f080"), "Has Double Wield", "A double weapon wield grants a 10% increase in physical damage. Only DK, MG, and RF can double wield.");

    public static AttributeDefinition DoubleWieldWeaponCount { get; } = new(new Guid("84252905-3dad-4e38-ae4d-c18fe2a99395"), "Double Wield Weapon Count", string.Empty);

    public static AttributeDefinition MagicSpeed { get; } = new(new Guid("ae32aa45-9c18-43b3-9f7b-648fd7f4b0ad"), "Magic Speed", string.Empty) { MaximumValue = 200f };

    public static AttributeDefinition WizardryBaseDmgIncrease { get; } = new(new Guid("d9dbaa2c-ba56-4f7f-a516-8de6354406fe"), "Wizardry Base Damage Increase", string.Empty);

    public static AttributeDefinition PhysicalBaseDmgIncrease { get; } = new(new Guid("104b4daa-c507-4cbb-af38-d53ddbb4817e"), "Physical Base Damage Increase", string.Empty);

    public static AttributeDefinition WalkSpeed { get; } = new(new Guid("9cddc598-e5f3-4372-9294-505455e4a40b"), "Walk Speed", string.Empty);

    public static AttributeDefinition MovementSpeed { get; } = new(new Guid("e29301be-626b-4b42-9f68-0dfac18b3856"), "Movement Speed", "The movement speed of a character on regular terrain.");

    public static AttributeDefinition MovementSpeedUnderwater { get; } = new(new Guid("12128dc7-0740-48a5-a653-e546191cd7e0"), "Underwater Movement Speed", "The movement speed of a character on underwater terrain.");

    public static AttributeDefinition MovementSpeedFactor { get; } = new(new Guid("003e1f2e-661d-4258-bef0-33111d5f4ad2"), "Movement Speed Factor", "The factor which is applied to the final movement speed of a character.");

    public static AttributeDefinition AttackDamageIncrease { get; } = new(new Guid("0765ccd2-c70a-4338-bf49-0d652364c223"), "Attack Damage Increase Multiplier", string.Empty);

    public static AttributeDefinition WizardryAttackDamageIncrease { get; } = new(new Guid("8f1cd5a5-3792-42fc-89b8-e6d50f997f4b"), "Wizardry Attack Damage Increase Multiplier", "The wizardry damage increase which is multiplied with the min/max wiz base damage and added to it.");

    public static AttributeDefinition RavenAttackDamageIncrease { get; } = new(new Guid("662467b2-cbcf-4347-9b39-a2bbee04e6d7"), "Raven Attack Damage Increase Multiplier", "The raven damage increase which is multiplied with the min/max raven base damage and added to it.");

    public static AttributeDefinition CurseAttackDamageIncrease { get; } = new(new Guid("2b8904d5-9901-40c0-bfde-66675672d9dc"), "Curse Attack Damage Increase Multiplier", "The cursed damage increase which is multiplied with the min/max curse base damage and added to it.");

    public static AttributeDefinition TwoHandedWeaponDamageIncrease { get; } = new(new Guid("ba3d57e9-68a5-47ac-a6e9-43793f4dde2a"), "Two-Handed Weapon Physical Damage Increase (Ancient Option)", "The physical damage increase which is multiplied with the final damage and added to it when using a two-handed weapon.");

    public static AttributeDefinition IsTwoHandedWeaponEquipped { get; } = new(new Guid("7426781f-cd87-4f2b-8b03-9447b670c632"), "Is Two-Handed Weapon Equipped", string.Empty);

    public static AttributeDefinition CrystalSwordIceChance { get; } = new(new Guid("a1b2c3d4-e5f6-47a8-b9c0-d1e2f3a4b5c6"), "Crystal Sword Ice Chance", string.Empty);

    public static AttributeDefinition IsBowEquipped { get; } = new(new Guid("8b1135b7-c323-4822-9b98-1a56c802bb6a"), "Is Bow Equipped", string.Empty);

    public static AttributeDefinition BowStrBonusDamage { get; } = new(new Guid("af19a56d-2f31-4a80-8df7-b99adf7d275b"), "Bow Strengthener Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition IsCrossBowEquipped { get; } = new(new Guid("edb70177-d824-45fc-8b76-7ae26859b7e5"), "Is Cross Bow Equipped", string.Empty);

    public static AttributeDefinition CrossBowStrBonusDamage { get; } = new(new Guid("dbad454a-eb1c-4fee-9b40-97ea70278bb5"), "Cross Bow Strengthener Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition CrossBowMasteryBonusDamage { get; } = new(new Guid("b3af7f51-6d6b-42fb-b8ff-689d03890f3e"), "Cross Bow Mastery PvP Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition ExtraProjectiles { get; } = new(new Guid("b9e4f3c2-a1d5-4b8e-7f2c-6d3a9e1f5c8b"), "Extra Projectiles", "The number of extra projectiles which is added to every multi-projectile skill which uses them.");

    public static AttributeDefinition TripleShotExtraProjectiles { get; } = new(new Guid("7f3b9c21-4a6e-4d8b-9f1c-2e5a7d9b3c64"), "Triple Shot Extra Projectiles", "The number of extra projectiles granted by the triple shot mastery.");

    public static AttributeDefinition SkillExtraProjectiles { get; } = new(new Guid("c4d8e2a6-1b5f-4e9c-8a3d-6f2b7c4e1a95"), "Skill Extra Projectiles", "The number of extra projectiles which a multi-projectile skill actually shoots.");

    public static AttributeDefinition MeleeAttackMode { get; } = new(new Guid("2121e586-b511-4d27-9e1a-67bfcacd7f41"), "Melee Attack Mode", "The elf's melee attack mode switch.");

    public static AttributeDefinition MeleeMinDmg { get; } = new(new Guid("a85bd4a5-9649-49f9-a7e2-b24d9114cc3e"), "Melee Minimum Damage", "The elf's minimum melee damage, which is added to close range attacks.");

    public static AttributeDefinition MeleeMaxDmg { get; } = new(new Guid("35a2224d-fd1c-4d19-b64b-eb7247530de4"), "Melee Maximum Damage", "The elf's maximum melee damage, which is added to close range attacks.");

    public static AttributeDefinition ArcheryAttackMode { get; } = new(new Guid("371e1237-6ae9-4ac1-9a7f-20cbec897091"), "Archery Attack Mode", "The elf's archery attack mode switch.");

    public static AttributeDefinition ArcheryMinDmg { get; } = new(new Guid("9308ef7c-4dc4-4a0a-8747-02aab7cc051a"), "Archery Minimum Damage", "The elf's minimum archery damage, which is added to projectile weapon attacks.");

    public static AttributeDefinition ArcheryMaxDmg { get; } = new(new Guid("ec807b7c-4004-4d13-bed2-326e13f8efeb"), "Archery Maximum Damage", "The elf's maximum archery damage, which is added to projectile weapon attacks.");

    public static AttributeDefinition GreaterDefenseBonus { get; } = new(new Guid("5a7c3e9b-d1f4-4b82-8a6d-2f3e1c9b7a4d"), "Greater Defense Bonus", string.Empty);

    public static AttributeDefinition GreaterDamageBonus { get; } = new(new Guid("5cfe3ed7-af45-4790-bdd9-0dc55b981296"), "Greater Damage Bonus", string.Empty);

    public static AttributeDefinition IsOneHandedSwordEquipped { get; } = new(new Guid("21b71774-eb4f-41f6-a0aa-0e600f41226c"), "Is One Handed Sword Equipped", string.Empty) { MaximumValue = 1f };

    public static AttributeDefinition OneHandedSwordBonusDamage { get; } = new(new Guid("60fa78a3-4e8c-4304-9077-5d3312eb1be8"), "One Handed Sword Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition WeaponMasteryAttackSpeed { get; } = new(new Guid("cd16d6fd-5495-4bd9-a112-dbaf83bb4008"), "Weapon Mastery Bonus Attack Speed (MST)", "A generic master tree attack speed bonus attribute, which serves as a bucket for \"mastery\" skills.");

    public static AttributeDefinition IsTwoHandedSwordEquipped { get; } = new(new Guid("15530767-556e-45f6-8c2d-9ac71fc4070f"), "Is Two Handed Sword Equipped", string.Empty);

    public static AttributeDefinition TwoHandedSwordStrBonusDamage { get; } = new(new Guid("c77f9c38-336b-43ae-8b82-a8d73612e9d2"), "Two Handed Sword Strengthener Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition TwoHandedSwordMasteryBonusDamage { get; } = new(new Guid("77b2b093-7418-4a71-ad52-12db162b4461"), "Two Handed Sword Mastery PvP Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition IsMaceEquipped { get; } = new(new Guid("47bd42d1-2e27-407b-92b5-925f418c30de"), "Is Mace Equipped", string.Empty);

    public static AttributeDefinition MaceBonusDamage { get; } = new(new Guid("e7f2a75f-e8f5-4877-a0d8-59d59041a973"), "Mace Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition IsSpearEquipped { get; } = new(new Guid("5cbbd700-b897-4425-aade-fde249318505"), "Is Spear Equipped", string.Empty);

    public static AttributeDefinition SpearBonusDamage { get; } = new(new Guid("207da941-cddc-4231-a82c-b76a2441b77a"), "Spear Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition MasterSkillPhysBonusDmg { get; } = new(new Guid("48bd920b-9c6f-4884-a307-ad3ab58b7927"), "Master Skill Physical Bonus Damage (MST)", "A generic master tree physical damage bonus attribute, which serves as a bucket for late stage bonus physical damage.");

    public static AttributeDefinition IsOneHandedStaffEquipped { get; } = new(new Guid("c452efd8-9ffe-4015-be93-8bc8d5d81572"), "Is One Handed Staff Equipped", string.Empty) { MaximumValue = 1f };

    public static AttributeDefinition OneHandedStaffBonusBaseDamage { get; } = new(new Guid("12f2f553-da04-432f-83e0-28f30c1b93a2"), "One Handed Staff Bonus Base Damage (MST)", string.Empty);

    public static AttributeDefinition IsTwoHandedStaffEquipped { get; } = new(new Guid("fe669b70-d36d-4f56-a1da-4a4b98ed503d"), "Is Two Handed Staff Equipped", string.Empty);

    public static AttributeDefinition TwoHandedStaffBonusBaseDamage { get; } = new(new Guid("8a46d105-4b58-4e42-b602-52715f6bee61"), "Two Handed Staff Bonus Base Damage (MST)", string.Empty);

    public static AttributeDefinition TwoHandedStaffMasteryBonusDamage { get; } = new(new Guid("1e6b1569-a36d-4c41-97b1-dd6e0a9746ee"), "Two Handed Staff Mastery PvP Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition IsStickEquipped { get; } = new(new Guid("85c46193-8ec9-4cce-b18b-f79e938fe9c3"), "Is Stick Equipped", string.Empty);

    public static AttributeDefinition IsBookEquipped { get; } = new(new Guid("1ee456b6-65ef-46e9-a90d-d3ba7d23cbf5"), "Is Book Equipped", string.Empty);

    public static AttributeDefinition BookBonusBaseDamage { get; } = new(new Guid("6b15592c-70a4-4ee0-a713-ddc4794313da"), "Book Bonus Base Damage (MST)", string.Empty);

    public static AttributeDefinition StickBonusBaseDamage { get; } = new(new Guid("0ef0d78b-9518-445b-be5a-469962af7c9d"), "Stick Bonus Base Damage (MST)", string.Empty);

    public static AttributeDefinition StickMasteryBonusDamage { get; } = new(new Guid("e79b2b06-9a32-451f-9b2d-2b91fd79b614"), "Stick Mastery PvP Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition ExplosionBonusDmg { get; } = new(new Guid("543e01c2-5c61-4473-acf9-8a63a987a230"), "Explosion Bonus Damage (MST)", "The explosion skill (book of samut) bonus damage, which rises with fire tome strengthener and is added at a late stage.");

    public static AttributeDefinition RequiemBonusDmg { get; } = new(new Guid("9354c6c8-5f85-440b-8649-3e18b7539d92"), "Requiem Bonus Damage (MST)", "The requiem skill (book of neil) bonus damage, which rises with wind tome strengthener and is added at a late stage.");

    public static AttributeDefinition PollutionBonusDmg { get; } = new(new Guid("9b7af584-db59-4770-bce9-1b5131bbde38"), "Pollution Bonus Damage (MST)", "The pollution skill (book of lagle) bonus damage, which rises with lightning tome strengthener and is added at a late stage.");

    public static AttributeDefinition SleepStrBonusChance { get; } = new(new Guid("3f9e2a7b-41c8-4d2e-9b0f-6a1c8d5e7b3f"), "Sleep Strengthener Bonus Chance (MST)", string.Empty);

    public static AttributeDefinition DrainLifeStrBonusHealing { get; } = new(new Guid("5b1aa436-2cf9-4a45-aaca-5b1aa4362cf9"), "Drain Life Strengthener Bonus Healing (MST)", string.Empty);

    public static AttributeDefinition IsScepterEquipped { get; } = new(new Guid("8650de3b-be11-458e-b352-4046ce264402"), "Is Scepter Equipped", string.Empty);

    public static AttributeDefinition ScepterStrBonusDamage { get; } = new(new Guid("4e4373a5-f5db-4d06-b5c1-ee798b58017e"), "Scepter Strengthener Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition ScepterMasteryBonusDamage { get; } = new(new Guid("39c1837c-b19f-4fa3-b16f-03a0f5ae624a"), "Scepter Mastery PvP Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition ScepterPetBonusDamage { get; } = new(new Guid("5706451d-6a73-4462-b559-31c7f847994e"), "Scepter Pet Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition IsHorseEquipped { get; } = new(new Guid("4cdc3ccc-9266-4eee-9c91-0e6aafa8b636"), "Is Horse Equipped", string.Empty);

    public static AttributeDefinition IsGloveWeaponEquipped { get; } = new(new Guid("bc8fffca-a593-4b64-be37-bf7edc97ca1e"), "Is Glove Weapon Equipped", string.Empty);

    public static AttributeDefinition GloveWeaponBonusDamage { get; } = new(new Guid("f9cb1174-0184-4f21-b71d-afc7359bc594"), "Glove Weapon Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition IncreaseBlockBonus { get; } = new(new Guid("8f2d1a7c-4e6b-4a9d-b1f3-5c7e8a2d9f0b"), "Increase Block Bonus", string.Empty);

    public static AttributeDefinition GloveWeaponMasteryDoubleDamageChance { get; } = new(new Guid("b7c2e1a9-5f4d-4b3a-8c6e-2d1f9a7b4c5e"), "Glove Weapon Mastery Double Damage Chance (MST)", string.Empty);

    public static AttributeDefinition SummonedMonsterHealthIncrease { get; } = new(new Guid("7b0625c8-da1a-4a5d-bca5-26aacda0bdc6"), "Summoned Monster Health Increase %", string.Empty);

    public static AttributeDefinition SummonedMonsterDefenseIncrease { get; } = new(new Guid("0d55cfca-751f-4e66-b327-635576a9a0b3"), "Summoned Monster Defense Increase", string.Empty);

    public static AttributeDefinition ComboBonus { get; } = new(new Guid("53a479fe-8a73-4a45-aaca-5b1aa4362cf9"), "Combo Bonus", string.Empty);

    public static AttributeDefinition IsSkillComboAvailable { get; } = new(new Guid("0b648f95-e9c1-4afd-90a6-3dd954bf6995"), "Is Skill Combo Available", string.Empty);

    public static AttributeDefinition GainHeroStatusQuestCompleted { get; } = new(new Guid("4a847231-171b-4fe2-a203-009cb4a26227"), "Is 'Gain Hero Status' Quest completed?", string.Empty);

    public static AttributeDefinition FinalDamageIncreasePvp { get; } = new(new Guid("20be9bfa-a2dc-4868-8abf-b6de4b51d4d2"), "Final Damage Increase (PvP)", string.Empty);

    public static AttributeDefinition BaseDamageBonusPvm { get; } = new(new Guid("fc9dd464-418e-4ed7-ba8a-38a423126b72"), "Base Damage Bonus (PvM)", string.Empty);

    public static AttributeDefinition BaseMaxDamageBonusPvm { get; } = new(new Guid("67dab353-0dc3-490b-b389-64065218da44"), "Maximum Base Damage Bonus (PvM)", string.Empty);

    public static AttributeDefinition SkillDamageBonusPvm { get; } = new(new Guid("bc9839fd-0256-442a-971d-8c09629a8ba7"), "Skill Damage Bonus (PvM)", string.Empty);

    public static AttributeDefinition ExcellentDamageBonusPvm { get; } = new(new Guid("e7f67da4-82be-4272-9b17-d39aff3495ea"), "Excellent Damage Bonus (PvM)", string.Empty);

    public static AttributeDefinition CriticalDamageChancePvm { get; } = new(new Guid("051f86aa-fd2c-4b83-b766-8aaa43329c6b"), "Critical Damage Chance (PvM)", string.Empty);

    public static AttributeDefinition DefenseBase { get; } = new(new Guid("eb098c46-60d4-4ca6-bbd4-5b6270a1407b"), "Base Defense", string.Empty);

    public static AttributeDefinition DefenseFinal { get; } = new(new Guid("0888ad48-0cc8-47ca-b6a3-99f3771aa5fc"), "Final Defense", string.Empty);

    public static AttributeDefinition DefensePvm { get; } = new(new Guid("b4201610-2824-4ec1-a145-76b15db9dec6"), "Defense (PvM)", string.Empty);

    public static AttributeDefinition DefensePvp { get; } = new(new Guid("28d14eb7-1049-45be-a7b7-d5e28e63943b"), "Defense (PvP)", string.Empty);

    public static AttributeDefinition DefenseShield { get; } = new(new Guid("f3db2083-500c-42a2-a487-b0ae68dfd331"), "Shield Defense (item)", string.Empty);

    public static AttributeDefinition DefenseRatePvm { get; } = new(new Guid("c520dd2d-1b06-4392-95ee-3c41f33e68da"), "Defense Rate (PvM)", string.Empty);

    public static AttributeDefinition DefenseRatePvp { get; } = new(new Guid("b995c627-c17b-4d24-9fa5-3830aacc6912"), "Defense Rate (PvP)", string.Empty);

    public static AttributeDefinition DamageReceiveDecrement { get; } = new(new Guid("9d9761ef-ef47-4e5c-8106-ebc555786f20"), "Damage Receive Multiplier", string.Empty);

    public static AttributeDefinition DamageReceiveHorseDecrement { get; } = new(new Guid("041b2811-05c0-49de-b083-4d1fbd7e6286"), "Damage Receive From Dark Horse Multiplier", string.Empty);

    public static AttributeDefinition ArmorDamageDecrease { get; } = new(new Guid("bfcf7096-44e9-473f-8162-416e9ad61477"), "Armor Damage Decrease", "The total excellent, harmony, and socket options damage decrease multiplier which is multiplied with the final damage and subtracted from it.");

    public static AttributeDefinition DefenseIncreaseWithEquippedShield { get; } = new(new Guid("41bcec8d-a7a8-4930-ab2e-a07d8bf1b86c"), "Defense Increase Multiplier With Equipped Shield", string.Empty);

    public static AttributeDefinition ShieldItemDefenseIncrease { get; } = new(new Guid("84c49dec-ec01-4835-89fd-7016e4e181d7"), "Shield Item Defense Increase Multiplier", string.Empty);

    public static AttributeDefinition SoulBarrierReceiveDecrement { get; } = new(new Guid("cbc5404a-6232-4bf3-9b85-9aa0ae0f9ba4"), "Soul Barrier Damage Receive Decrement", "The soul barrier skill receive damage multiplier which is multiplied with the final damage and subtracted from it.") { MaximumValue = 0.7f };

    public static AttributeDefinition SoulBarrierManaTollPerHit { get; } = new(new Guid("25315c15-c884-4b45-9883-9a92693dc455"), "Soul Barrier Mana Toll Per Received Hit", "A mana requirement which must be met for the soul barrier skill decrement.");

    public static AttributeDefinition BonusDefenseWithShield { get; } = new(new Guid("05f08d89-9bc6-4164-9b30-26efaf4c0e0f"), "Defense Increase Bonus (absolute) With equipped Shield (MST)", string.Empty);

    public static AttributeDefinition BonusDefenseRateWithShield { get; } = new(new Guid("c8cf9ce1-f7ac-48de-bfcc-349abbfb1fca"), "Defense Rate (PvM) Increase Bonus (absolute) With equipped Shield (MST)", string.Empty);

    public static AttributeDefinition ArmorSetDefenseBonus { get; } = new(new Guid("8e4f1b2c-9d3a-4712-a5b8-6f2e9d1c3a4b"), "Armor Set Defense Bonus (MST)", string.Empty);

    public static AttributeDefinition MasterWingDefenseBonus { get; } = new(new Guid("2a5e7c91-4b8d-4f36-91a2-7c8e4b5d9f12"), "Third Wing Defense Bonus (MST)", string.Empty);

    public static AttributeDefinition MasterWingAttackBonus { get; } = new(new Guid("6c9d2e84-7f1a-4b53-82d4-9e1f3a6c7b24"), "Third Wing Attack Bonus (MST)", string.Empty);

    public static AttributeDefinition MasterWingAbsorbBonus { get; } = new(new Guid("4f8b1d63-2e9c-4a75-b3e1-8d2c5f9a4e36"), "Third Wing Absorb Bonus (MST)", string.Empty);

    public static AttributeDefinition BonusDamageWithScepter { get; } = new(new Guid("7977fe44-fc22-4a6b-a4e0-ba522fe807df"), "Damage Increase Bonus (absolute) With equipped Scepter", string.Empty);

    public static AttributeDefinition BonusDamageWithScepterCmdDiv { get; } = new(new Guid("9a3c99c4-4f94-4cd0-8bfc-c8b870cd5fe4"), "Damage Increase Bonus (absolute) With equipped Scepter Command Divisor (MST)", string.Empty);

    public static AttributeDefinition BonusDefenseWithHorse { get; } = new(new Guid("8d22e36c-eb36-47db-8ce0-9abd599c533c"), "Defense Increase Bonus (absolute) With equipped Horse (MST)", string.Empty);

    public static AttributeDefinition BerserkerManaMultiplier { get; } = new(new Guid("9b6aa0da-9aba-4c14-b094-f1ac70bcb52d"), "Berserker Mana Multiplier", "The berserker mana multiplier which is used to increase both the caster's mana and damage (any type).");

    public static AttributeDefinition BerserkerHealthDecrement { get; } = new(new Guid("d1948382-23f6-43a4-ad84-69227bf2aba3"), "Berserker Health Decrement", "The berserker health decrement which should have a maximum value of -10%.");

    public static AttributeDefinition BerserkerCurseMultiplier { get; } = new(new Guid("ad1a3a3f-b461-4cae-b3a3-d03dd0714a96"), "Berserker Curse Multiplier (MST)", "The berserker strengthener curse damage multiplier which is multiplied with the base min/max and added to it.");

    public static AttributeDefinition BerserkerWizardryMultiplier { get; } = new(new Guid("8da7b8c2-f28b-4472-ae8f-28f08d4e7e93"), "Berserker Wizardry Multiplier", "The berserker wizardry damage multiplier which is multiplied with the base min/max and added to it.");

    public static AttributeDefinition BerserkerProficiencyMultiplier { get; } = new(new Guid("55124c97-6ef3-4c46-aec9-d01c11be18a4"), "Berserker Proficiency Multiplier (MST)", "The berserker proficiency damage multiplier added to the wizardry multiplier.");

    public static AttributeDefinition BerserkerMinPhysDmgBonus { get; } = new(new Guid("81b5b942-a6d4-4343-bd4d-106cfff34f4e"), "Berserker Minimum Physical Damage Bonus", string.Empty);

    public static AttributeDefinition BerserkerMaxPhysDmgBonus { get; } = new(new Guid("602d5fc4-ab85-423a-9c91-d23b0a28996c"), "Berserker Maximum Physical Damage Bonus", string.Empty);

    public static AttributeDefinition BerserkerMinWizDmgBonus { get; } = new(new Guid("dfcec75a-bfb4-4fd4-922d-12eaab4aef18"), "Berserker Minimum Wizardry Damage Bonus", string.Empty);

    public static AttributeDefinition BerserkerMaxWizDmgBonus { get; } = new(new Guid("b2a85454-b442-44c5-bad0-4933f0c5e6e0"), "Berserker Maximum Wizardry Damage Bonus", string.Empty);

    public static AttributeDefinition BerserkerMinCurseDmgBonus { get; } = new(new Guid("06ba893f-f9ef-4813-8233-dab0d83cc4ec"), "Berserker Minimum Curse Damage Bonus", string.Empty);

    public static AttributeDefinition BerserkerMaxCurseDmgBonus { get; } = new(new Guid("b519555a-748d-4462-a8c0-a7e7da0c3b67"), "Berserker Maximum Curse Damage Bonus", string.Empty);

    public static AttributeDefinition WeaknessPhysDmgDecrement { get; } = new(new Guid("37497650-139b-4da1-9fb6-27aeb8f04cf6"), "Weakness Physical Damage Decrement", "The inflicted physical damage decrement due to the magic effects of weakness or killing blow skills, which is multiplied with the final damage and subtracted from it.");

    public static AttributeDefinition InnovationDefDecrement { get; } = new(new Guid("d8b3b1c9-b409-4a07-8f4d-8f315dcb173a"), "Innovation Defense Decrement", "The defense decrement due to the magic effect of innovation skill, which is multiplied with the final defense and subtracted from it.");

    public static AttributeDefinition DefenseDecrement { get; } = new(new Guid("d19a0e33-5c9a-4b8e-af12-3c4d5e6f7890"), "Defense Decrement", "The defense decrement due to magic effects of various skills, which is multiplied with the final defense and subtracted from it.");

    public static AttributeDefinition IsShieldEquipped { get; } = new(new Guid("394dfaa0-b18d-44da-a99d-094bc5e7c9c5"), "Is Shield Equipped", string.Empty);

    public static AttributeDefinition IsIced { get; } = new(new Guid("4a0266f4-b15f-48d7-a9bb-7dcb657124d0"), "Is iced", "The player can only move slowly");

    public static AttributeDefinition IsFrozen { get; } = new(new Guid("18b8933a-28c3-4b79-9350-ffe5f648b754"), "Is frozen", "The player can't move because he is frozen (ice arrow).");

    public static AttributeDefinition IsPoisoned { get; } = new(new Guid("f8970d12-069b-4a18-8e18-a9296b85b4ed"), "Is poisoned", "The player is poisoned and loses health");

    public static AttributeDefinition IsStunned { get; } = new(new Guid("22c86baf-7f27-478d-8075-e4465c2859dd"), "Is stunned", "The player is stunned and can't move.");

    public static AttributeDefinition IsAsleep { get; } = new(new Guid("0518f532-7a8f-4491-8a23-98b620608cb3"), "Is asleep", "The player is asleep and can't move until hit.");

    public static AttributeDefinition IsBleeding { get; } = new(new Guid("bd5c685d-c360-4cc5-a43e-46644ad61f09"), "Is bleeding", "The player is damaged every second for a while.");

    public static AttributeDefinition IceResistance { get; } = new(new Guid("47235c36-41bb-44b4-8823-6fc415709f59"), "Ice Resistance", string.Empty);

    public static AttributeDefinition FireResistance { get; } = new(new Guid("9ae4d80d-5706-48b9-ad11-eac4fe088a81"), "Fire Resistance", string.Empty);

    public static AttributeDefinition WaterResistance { get; } = new(new Guid("3af88672-d8db-44e1-937a-7e6484134c39"), "Water Resistance", string.Empty);

    public static AttributeDefinition EarthResistance { get; } = new(new Guid("4470890f-00ce-44a6-badb-203684b6014d"), "Earth Resistance", string.Empty);

    public static AttributeDefinition WindResistance { get; } = new(new Guid("03a29c46-7b7e-424d-8325-8390692570c3"), "Wind Resistance", string.Empty);

    public static AttributeDefinition PoisonResistance { get; } = new(new Guid("3d50d0b7-63a2-4da9-8855-12173eae6b39"), "Poison Resistance", string.Empty);

    public static AttributeDefinition LightningResistance { get; } = new(new Guid("3e339393-2d17-452e-81d9-3987947a407f"), "Lightning Resistance", string.Empty);

    public static AttributeDefinition IceDamageBonus { get; } = new(new Guid("9d96e235-2615-4de4-9c1e-56f4a6b8cdc0"), "Ice Damage Bonus", string.Empty);

    public static AttributeDefinition FireDamageBonus { get; } = new(new Guid("04b2bad0-5993-4bf6-b5bf-390e8b7696c8"), "Fire Damage Bonus", string.Empty);

    public static AttributeDefinition WaterDamageBonus { get; } = new(new Guid("404e4bbc-b62b-4330-a383-ef6a732a18d7"), "Water Damage Bonus", string.Empty);

    public static AttributeDefinition EarthDamageBonus { get; } = new(new Guid("8e928d90-cb7b-4cb1-97e8-748bde2b1704"), "Earth Damage Bonus", string.Empty);

    public static AttributeDefinition WindDamageBonus { get; } = new(new Guid("1eb5ff3a-d964-414e-a917-01bf2705b27d"), "Wind Damage Bonus", string.Empty);

    public static AttributeDefinition PoisonDamageBonus { get; } = new(new Guid("36746fe4-d09a-466d-b45e-0a80cfe3f291"), "Poison Damage Bonus", string.Empty);

    public static AttributeDefinition LightningDamageBonus { get; } = new(new Guid("c588bac4-38da-4377-805b-909b0a6df8a0"), "Lightning Damage Bonus", string.Empty);

    public static AttributeDefinition DamageReflection { get; } = new(new Guid("1535a2fb-6094-48b8-8578-086ba166a0f7"), "Damage Reflection", string.Empty);

    public static AttributeDefinition ManaRecoveryMultiplier { get; } = new(new Guid("e4ec7913-5004-48fc-acb1-e1764237a251"), "Mana Recovery Multiplier", string.Empty);

    public static AttributeDefinition HealthRecoveryMultiplier { get; } = new(new Guid("0a427a13-3708-4125-ba83-a2df7c0753b8"), "Health Recovery Multiplier", string.Empty);

    public static AttributeDefinition AbilityRecoveryMultiplier { get; } = new(new Guid("a3e274f5-fa74-4e6a-97ea-d0930aaf0374"), "Ability Recovery Multiplier", string.Empty);

    public static AttributeDefinition ShieldRecoveryMultiplier { get; } = new(new Guid("6b99aa99-c1a3-413b-8c70-602567eb5163"), "Shield Recovery Multiplier", string.Empty);

    public static AttributeDefinition PoisonDamageMultiplier { get; } = new(new Guid("8581cd4d-c6ae-4c35-9147-9642de7cc013"), "Poison Damage Multiplier", string.Empty);

    public static AttributeDefinition BleedingDamageMultiplier { get; } = new(new Guid("12c20f28-f219-4044-899d-e9277d251515"), "Bleeding Damage Multiplier", string.Empty);

    public static AttributeDefinition ManaRecoveryAbsolute { get; } = new(new Guid("33de588d-1fab-493a-8fb1-837bf9c5131f"), "Mana Recovery Absolute Increase", string.Empty);

    public static AttributeDefinition HealthRecoveryAbsolute { get; } = new(new Guid("cbc4ab00-fd01-44d4-823a-d04b5e208aa0"), "Health Recovery Absolute Increase", string.Empty);

    public static AttributeDefinition AbilityRecoveryAbsolute { get; } = new(new Guid("19a76d11-b7aa-4c1e-885c-2b7e29071e3f"), "Ability Recovery Absolute Increase", string.Empty);

    public static AttributeDefinition ShieldRecoveryAbsolute { get; } = new(new Guid("323f479d-3205-4e24-b9bc-0a3efc851edf"), "Shield Recovery Absolute", string.Empty);

    public static AttributeDefinition ShieldRecoveryEverywhere { get; } = new(new Guid("3d0a78ff-ccd4-442e-8b4e-64e5082abd78"), "Shield Recovery Active Everywhere", "By default, shield recovery is limited to the safezone only. With this attribute (value >= 1), recovery works everywhere on a map.");

    public static AttributeDefinition IsShieldRecoveryActive { get; } = new(new Guid("8f2c4d7e-b1a9-4e3f-9c5d-2a1b7e8f3c4d"), "Is Shield Recovery Active", string.Empty);

    public static AttributeDefinition ShieldRecoveryHiatus { get; } = new(new Guid("5a7e2b9c-3d1f-4a8e-b6c2-1e7d4a9f2b3c"), "Shield Recovery Hiatus", "The seconds since when shield recovery was last interrupted, either by leaving a safezone, the shield being damaged or maxing out.");

    public static AttributeDefinition ShieldRecoveryRampFactor { get; } = new(new Guid("c3e8f1a7-4b9d-4c5e-8a2f-3d6e1c9b5a7f"), "Shield Recovery Ramp Factor", "The factor by which shield recovery increases. Rises linearly with the uninterrupted shield recovery duration.") { MaximumValue = 3f };

    public static AttributeDefinition AbilityUsageReduction { get; } = new(new Guid("5a712bef-ea3c-404a-90db-0fc37cdc65d4"), "Ability Usage Reduction", "Factor (0~1) which describes how much of required ability of a skill is not consumed.");

    public static AttributeDefinition ManaUsageReduction { get; } = new(new Guid("95548e17-f00e-4b22-a1ae-4cbb0c84c7d1"), "Mana Usage Reduction", "Factor (0~1) which describes how much of required mana of a skill is not consumed.");

    public static AttributeDefinition CriticalDamageChance { get; } = new(new Guid("ade8092e-870f-4968-b707-8bfd6cbf8ffc"), "Critical Damage Chance", string.Empty);

    public static AttributeDefinition ExcellentDamageChance { get; } = new(new Guid("577ae8d4-d9e5-4a1f-9a69-45d1a2519eee"), "Excellent Damage Chance", string.Empty);

    public static AttributeDefinition DefenseIgnoreChance { get; } = new(new Guid("56bdc72e-9d37-4eda-8ac8-9e12473966fc"), "Defense Ignore Chance", string.Empty);

    public static AttributeDefinition ShieldBypassChance { get; } = new(new Guid("7f6f1804-271e-40df-a970-0ce19064a54b"), "Shield Bypass Chance", string.Empty);

    public static AttributeDefinition DoubleDamageChance { get; } = new(new Guid("2b8a03e6-1cc2-48a0-8633-3f36e17050f4"), "Double Damage Chance", string.Empty);

    public static AttributeDefinition MasteryStunChance { get; } = new(new Guid("610d3259-1158-424a-8738-9eb7a71de600"), "Mastery Stun Chance (MST)", "A generic master tree stun chance attribute, which serves as a bucket for \"mastery\" skills.");

    public static AttributeDefinition MaceMasteryStunChance { get; } = new(new Guid("6e3a9f2d-5b7c-4d8e-a1f3-2c9e5b7d4f6a"), "Mace Mastery Stun Chance (MST)", string.Empty);

    public static AttributeDefinition MasteryMoveTargetChance { get; } = new(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"), "Mastery Move Target Chance (MST)", "A generic master tree move target chance attribute, which serves as a bucket for \"mastery\" skills.");

    public static AttributeDefinition RagefulBlowMasteryDurabilityDecChance { get; } = new(new Guid("2f8a5d3b-9c7e-4f1a-b6d2-8e3c5a7f9b1d"), "Rageful Blow Mastery Durability Decrease Chance (MST)", string.Empty);

    public static AttributeDefinition DurabilityReductionFactor { get; } = new(new Guid("3c9e7f2a-b1d4-8e6f-5a0c-1d8f3b5e7a2d"), "Durability Reduction Factor", string.Empty);

    public static AttributeDefinition SpearMasteryDoubleDamageChance { get; } = new(new Guid("5d9e2a7b-3c4f-8e1a-b5d6-2e7f9c4a1b8d"), "Spear Mastery Double Damage Chance (MST)", string.Empty);

    public static AttributeDefinition SwellLifeHealthIncrease { get; } = new(new Guid("9c4e7b2a-f1d6-4a3e-b8c5-1d7f2e9a3b4c"), "Swell Life Health Increase", string.Empty);

    public static AttributeDefinition SwellLifeManaIncrease { get; } = new(new Guid("8b4f1c6d-9a2e-4f7b-a3d5-1e9c7f2a4b6d"), "Swell Life Mana Increase", string.Empty);

    public static AttributeDefinition ManaAfterMonsterKillMultiplier { get; } = new(new Guid("3de9dee5-c717-456b-8e94-6c224553674f"), "Mana recover after Monster kill, multiplier of max mana", string.Empty);

    public static AttributeDefinition HealthAfterMonsterKillMultiplier { get; } = new(new Guid("0498aa9e-a4bb-4de5-b112-58d921101899"), "Health recover after Monster kill, multiplier of max health", string.Empty);

    public static AttributeDefinition ShieldAfterMonsterKillMultiplier { get; } = new(new Guid("783f0178-c23c-4f20-be10-b73d3d31d4f6"), "Shield recover after Monster kill, multiplier of max shield", string.Empty);

    public static AttributeDefinition AbilityAfterMonsterKillMultiplier { get; } = new(new Guid("47433cd1-c7d5-4bf5-ac52-e0f33bf90504"), "Ability recover after Monster kill, multiplier of max ability", string.Empty);

    public static AttributeDefinition ManaAfterMonsterKillAbsolute { get; } = new(new Guid("c8491372-ff87-41df-a89e-0b912f0ea8f5"), "Mana recover after Monster kill, absolute", string.Empty);

    public static AttributeDefinition HealthAfterMonsterKillAbsolute { get; } = new(new Guid("7f56242c-b060-40ec-b250-85cf933a22ed"), "Health recover after Monster kill, absolute", string.Empty);

    public static AttributeDefinition ShieldAfterMonsterKillAbsolute { get; } = new(new Guid("d2fc4d9c-3c1b-4555-ae5f-8ee90728dbf4"), "Shield recover after Monster kill, absolute", string.Empty);

    public static AttributeDefinition AbilityAfterMonsterKillAbsolute { get; } = new(new Guid("477e1363-3087-4b8e-aaae-153b2c2746cb"), "Ability recover after Monster kill, absolute", string.Empty);

    public static AttributeDefinition ShieldDecreaseRateIncrease { get; } = new(new Guid("a0f376c9-c9c6-4e0d-83d6-24ec005e282e"), "SD decrease rate increase", "The damage absorbed by the opponents' shield in PVP directly translates into HP damange according to set value.");

    public static AttributeDefinition ShieldRateIncrease { get; } = new(new Guid("c2ffba46-4dc3-4861-84f5-313ded038997"), "SD Rate Increase", "Increases the shield’s damage absorb rate in PVP according to set value.");

    public static AttributeDefinition WeaponAndArmorDurationIncrease { get; } = new(new Guid("03ebe702-90ff-473c-8cbb-e83669fe3c68"), "Weapon And Armor Duration Increase (MST)", string.Empty);

    public static AttributeDefinition JewelryAndWingsDurationIncrease { get; } = new(new Guid("e539fdd2-72c5-484a-b0f4-40565abaedd9"), "Jewelry And Wings Duration Increase (MST)", string.Empty);

    public static AttributeDefinition PetDurationIncrease { get; } = new(new Guid("e9cca156-e0de-4113-a249-b7cd4c0f610d"), "Pet Duration Increase (MST)", string.Empty);

    public static AttributeDefinition TrainablePetDurationIncrease { get; } = new(new Guid("b4455150-d3a9-4a5f-914b-f41f9387fe9a"), "Trainable Pet Duration Increase (MST)", string.Empty);

    public static AttributeDefinition WeaponDurationIncrease { get; } = new(new Guid("c37dbd05-25a9-4c61-94ea-5a27781d0cd4"), "Weapon Duration Increase", string.Empty);

    public static AttributeDefinition HorseLevel { get; } = new(new Guid("9af1f91f-6093-4cde-beda-a118f10f2e29"), "Dark Horse Level", string.Empty);

    public static AttributeDefinition RavenLevel { get; } = new(new Guid("2c9aa85c-ab8b-4e0f-8f0b-bc6e49ee134e"), "Dark Raven Level", string.Empty);

    public static AttributeDefinition RavenBonusDamage { get; } = new(new Guid("3f77ad23-3833-4f2f-a264-23f7a4688fda"), "Dark Raven Bonus Damage (MST)", string.Empty);

    public static AttributeDefinition RavenMinimumDamage { get; } = new(new Guid("d03b0a96-8233-42a5-9ea1-d92d5f91ce13"), "Minimum damage of the dark raven.", string.Empty);

    public static AttributeDefinition RavenMaximumDamage { get; } = new(new Guid("9f427253-7d5e-4766-bdd7-a8d7ae9dc715"), "Maximum damage of the dark raven.", string.Empty);

    public static AttributeDefinition RavenAttackRate { get; } = new(new Guid("740634ff-9da3-4642-807f-89a30f3dc5d6"), "Attack rate of the dark raven.", string.Empty);

    public static AttributeDefinition RavenAttackSpeed { get; } = new(new Guid("3359f7e9-936c-48dd-bb0a-e44e2347d3ca"), "Attack speed of the dark raven.", string.Empty);

    public static AttributeDefinition RavenCriticalDamageChance { get; } = new(new Guid("d9c8d708-f94a-430e-b812-99a2f3f0768e"), "Raven critical damage chance", string.Empty);

    public static AttributeDefinition RavenExcDamageChance { get; } = new(new Guid("31ef09b0-0f79-439b-900c-c9350bad99df"), "Raven exc damage chance", string.Empty);

    public static AttributeDefinition MaximumGuildSize { get; } = new(new Guid("898ef69b-3965-4dbf-9783-e9709698236b"), "Maximum Guild Size", string.Empty);

    public static AttributeDefinition MaximumAllianceSize { get; } = new(new Guid("b3c7e9d2-5a1f-4e8b-92c7-6d3f8a4b7e5c"), "Maximum Alliance Size", string.Empty);

    public static AttributeDefinition FullyRecoverManaAfterHitChance { get; } = new(new Guid("eb06d3a2-da82-4b81-81b9-a16d39974531"), "Chance to fully recover mana when getting hit", "3rd Wing Option");

    public static AttributeDefinition FullyRecoverHealthAfterHitChance { get; } = new(new Guid("3ca72c07-9c2c-4fc5-8bcb-9bd737f83664"), "Chance to fully recover health when getting hit", "3rd Wing Option");

    public static AttributeDefinition FullyRecoverShieldAfterHitChance { get; } = new(new Guid("9c2e7f48-1d6b-439a-8e5f-3b7d9a1c6e48"), "Chance to fully recover shield when getting hit", "Master Skill Tree");

    public static AttributeDefinition CastInvincibilityChance { get; } = new(new Guid("5d3a9e71-8c2f-4d64-a9b7-1e4f6c8d3a52"), "Cast Invincibility Chance (MST)", "Master Skill Tree");

    public static AttributeDefinition FullyReflectDamageAfterHitChance { get; } = new(new Guid("1f7c1e04-4fbd-4fcb-a6c2-eb51a91d8c3e"), "Chance to fully reflect damage when getting hit", "3rd Wing Option");

    public static AttributeDefinition HealthLossAfterHit { get; } = new(new Guid("d84a719b-d18e-433e-bf55-9f08a214ab00"), "Health loss after hitting a target", "Caused by wearing wings");

    public static AttributeDefinition SkillExtraManaCost { get; } = new(new Guid("321b9b7d-ef8c-45fc-9ca7-f511fc7d802b"), "Skill extra mana cost", "Caused by infinity arrow effect");

    public static AttributeDefinition CanFly { get; } = new(new Guid("ec34c673-84de-4811-8962-cd2164a2248c"), "Requirement of the Icarus map.", "You can enter Icarus only with wings, dinorant, fenrir.");

    public static AttributeDefinition HitShockChance { get; } = new(new Guid("049415d6-bfd5-4c0e-8cf1-41d6c41a2892"), "Hit Shock Chance", "The chance between 0 and 1 that a qualifying hit causes hit shock.");

    public static AttributeDefinition HitShockDamageThreshold { get; } = new(new Guid("22f07e43-9a6a-4007-9eb4-d1b549f7fdc3"), "Hit Shock Damage Threshold", "The minimum damage required for a hit to cause hit shock.");

    public static AttributeDefinition ShieldRatio { get; } = new(new Guid("7d2f9a1e-4c6b-48d3-a7f1-9e2c5b8d4a6f"), "Shield Ratio", "The ratio that defines how much of the hit damage goes to shield.") { MaximumValue = 1f };

    public static AttributeDefinition OverShieldBurstDamageRatio { get; } = new(new Guid("9a2d4f7c-b6e1-4a83-9d2f-1c7e5b3a8d4f"), "Over-shield Burst Damage Ratio", "The over-shield health damage ratio that triggers a shield burst effect to be displayed.");

    public static AttributeDefinition IsUniriaEquipped { get; } = new(new Guid("68338496-a8c6-4884-b595-64390861e7e6"), "Is Uniria Equipped", string.Empty);

    public static AttributeDefinition IsDinorantEquipped { get; } = new(new Guid("c52b5ca4-34ba-4e31-963b-e37089671c37"), "Is Dinorant Equipped", string.Empty);

    public static AttributeDefinition IsPetSkeletonEquipped { get; } = new(new Guid("56aa4fc4-33c6-47dc-9512-7b5f2ad829da"), "Is Pet Skeleton Equipped", string.Empty);

    public static AttributeDefinition IsBrownPandaRingEquipped { get; } = new(new Guid("2c4e8a19-7f3b-4d15-8a61-9e2c4b7d1032"), "Is Brown Panda Ring Equipped", string.Empty);

    public static AttributeDefinition MoonstonePendantEquipped { get; } = new(new Guid("4bc010d0-9e75-4ecb-8963-08a3697278c3"), "Requirement of the Kanturu Event Map during the event.", "You can enter the Kanturu Event only with an equipped Moonstone Pendant.");

    public static AttributeDefinition AmmunitionConsumptionRate { get; } = new(new Guid("4cd0b1ae-3fe0-499b-b421-4e4078182090"), "The amount of ammo which is required to perform certain skills.", "You can only execute certain skills if you have enough ammo, or if this rate is 0.");

    public static AttributeDefinition AmmunitionAmount { get; } = new(new Guid("064543e6-2559-4033-b363-ae76214e7dee"), "The amount of ammo which is equipped.", "You can only execute certain skills if you have enough ammo, or if the ammo consumption rate is 0.");

    public static AttributeDefinition AmmunitionDamageBonus { get; } = new(new Guid("c715cc22-9d8a-4056-bb5e-ac681cfc9e44"), "Ammunition Damage Bonus", "The ammunition damage bonus (relative) which is multiplied by the min/max base damage.");

    public static AttributeDefinition IsInSafezone { get; } = new(new Guid("82044df9-f528-4ad6-9aaa-6feaa4c786e7"), "Flag, if the character is located in a safezone of a game map", "Characters at the safezone recover shield and additional ability.");

    public static AttributeDefinition IsResting { get; } = new(new Guid("7a4e2d9f-b1c3-48f5-9d2e-1a6f8c3e5b7d"), "Flag, if the character is resting (sitting, leaning or hanging)", "Characters resting recover additional health and mana.");

    public static AttributeDefinition IsUnderwater { get; } = new(new Guid("72a684c1-102b-4fde-b637-2665add5f4ae"), "Flag, if the character is located on an underwater game map", "Characters on underwater maps use underwater movement speed attributes.");

    public static AttributeDefinition IsMuHelperActive { get; } = new(new Guid("1fbd3cc0-dfdc-4a19-9b73-5b2dc0e12983"), "Is MU Helper active", string.Empty);

    public static AttributeDefinition TransformationSkin { get; } = new(new Guid("e5b886b0-b1a6-4ea2-8ef9-08d27aadb7c3"), "Character to Monster transformation", "This value is > 0, when the character got transformed into a monster, by wearing a transformation ring. The value specifies the type of monster (skin).");

    public static AttributeDefinition IsInvisible { get; } = new(new Guid("8b0721bc-7ac6-4677-b488-ed4319ae9a56"), "Is invisible", "This value is > 0, when the character is either a game master which used the hide-command, or when a player is spectating a duel.");

    public static AttributeDefinition NearbyPartyMemberCount { get; } = new(new Guid("585cb9c8-fa23-4995-aba9-3327321a6f44"), "Nearby party member count", "Defines how many party members are currently nearby.");

    public static AttributeDefinition CraftingBonusPercentage { get; } = new(new Guid("a1b714d3-af71-446a-8c8b-227fab856d58"), "Crafting bonus percentage", "Defines the percentage points which are added to the success rate of item craftings, e.g. of the chaos machine. A negative value decreases it.");

    public static AttributeDefinition SkillLevel { get; } = new(new Guid("bb84dc85-d153-4bde-84d6-0b893d653810"), "Skill level", "Defines the level of a skill.");

    public static AttributeDefinition RequiredStrengthReduction { get; } = new(new Guid("60a6b398-24bc-4c2a-8a0b-695d6fa11349"), "Strength Requirement reduction", "Items with this option require less strength, according to the option's value.");

    public static AttributeDefinition RequiredAgilityReduction { get; } = new(new Guid("2fe2cc3b-07e4-4d5f-bd89-c1928d4de5c3"), "Agility Requirement reduction", "Items with this option require less agility, according to the option's value.");

    public static AttributeDefinition RequiredEnergyReduction { get; } = new(new Guid("f0cb6861-dfda-43cc-ab4f-677636c83a77"), "Energy Requirement reduction", "Items with this option require less energy, according to the option's value.");

    public static AttributeDefinition RequiredVitalityReduction { get; } = new(new Guid("72d13c56-8ce7-45ca-a78a-3b5995e724c7"), "Vitality Requirement reduction", "Items with this option require less vitality, according to the option's value.");

    public static AttributeDefinition RequiredLeadershipReduction { get; } = new(new Guid("8e6244b8-8e88-4413-b18e-0d2812830dfe"), "Leadership Requirement reduction", "Items with this option require less leadership, according to the option's value.");

    public static AttributeDefinition NovaStageDamage { get; } = new(new Guid("9185a46a-4c56-4ff1-a0d2-c0cd58cb17fb"), "Nova Stage Damage", "The currently reached nova stage bonus which depends on the duration of the skill.");

    public static AttributeDefinition IsVip { get; } = new(new Guid("195474d6-59a2-4033-9c30-8628ecc0097e"), "Is VIP", "The flag, if an account is a VIP.");

    public static AttributeDefinition PointsPerReset { get; } = new(new Guid("a34f4f57-b364-4cdb-9989-64cedd2cd831"), "Points Per Reset", "The number of points the player will receive for reset, overwrites the default 'PointsPerReset' value of the reset configuration.");

    public static AttributeDefinition SkillBaseMultiplier { get; } = new(new Guid("fed72f38-5807-454e-8126-f178e93c80d4"), "Skill Base Damage Multiplier (skill attribute)", string.Empty);

    public static AttributeDefinition SkillBaseDamageBonus { get; } = new(new Guid("89e27e6f-2f84-4b69-9daa-4ee2a6e3bccc"), "Skill Base Damage Bonus (skill attribute)", string.Empty);

    public static AttributeDefinition SkillFinalMultiplier { get; } = new(new Guid("ac72cae4-973c-46bb-be3b-f6260e8ddfa8"), "Skill Final Damage Multiplier (skill attribute)", string.Empty);

    public static AttributeDefinition SkillFinalMultiplierPvm { get; } = new(new Guid("a7c24dfa-7f97-42a6-90c4-1f634c77ad71"), "Skill Final Damage Multiplier (PvM) (skill attribute)", string.Empty);

    public static AttributeDefinition MasterSkillValue { get; } = new(new Guid("24e5ed6d-eb97-41c1-b013-60b8d9eb8b9c"), "Master Skill Value (skill attribute)", string.Empty);

    public static AttributeDefinition MasterSkillEffectValue { get; } = new(new Guid("5c1f0a42-7e2b-4c8d-9a63-1b7e4d2f8c05"), "Master Skill Extra Effect Value (MST)", string.Empty);

    public static AttributeDefinition IronDefenseBonus { get; } = new(new Guid("cc7846ba-c2b9-4b7b-b8cc-fad206f5e2a2"), "Iron Defense Bonus (MST)", string.Empty);

    public static AttributeDefinition BlessBonus { get; } = new(new Guid("7fda4201-92ba-498c-af3c-727639f2c9d7"), "Bless Bonus (MST)", string.Empty);

    public static AttributeDefinition BloodHowlingChance { get; } = new(new Guid("3e91b7c4-58a2-4d6f-9c13-a7e2f05b8d41"), "Blood Howling Bleeding Chance", string.Empty);

    public static AttributeDefinition BloodHowlingBonus { get; } = new(new Guid("d6a0f2e8-91c4-4b37-8e5d-2c7b49a1f063"), "Blood Howling Bonus (MST)", string.Empty);

    public static AttributeDefinition ComboDamageIncrease { get; } = new(new Guid("9e3b7c21-4a5d-4f86-b0c2-6d8e1f3a5b47"), "Combo Damage Increase (MST)", string.Empty);

    public static AttributeDefinition SummonedMonsterAttackIncrease { get; } = new(new Guid("2f6a8d13-5b7c-4e90-a1d4-8c3b6e2f7a19"), "Summoned Monster Attack Increase (MST)", string.Empty);

    public static AttributeDefinition RavenDoubleDamageChance { get; } = new(new Guid("7d2c9e54-1a3b-4f6e-8b07-3e5a9c1d6f82"), "Raven Double Damage Chance (MST)", string.Empty);

    public static AttributeDefinition RavenDefenseIgnoreChance { get; } = new(new Guid("4b8e1f37-6c2d-4a95-9e10-7f4c2b8d3a66"), "Raven Defense Ignore Chance (MST)", string.Empty);

    public static AttributeDefinition BerserkerMasteryDamageBonus { get; } = new(new Guid("ba5baf96-23ab-4f59-8476-12147ed2bed7"), "Berserker Mastery Damage Bonus (MST)", string.Empty);

    public static AttributeDefinition SkillFinalDamageBonus { get; } = new(new Guid("155d8045-5cd1-4238-befc-fcf8c46f94e3"), "Skill Final Damage Bonus (skill attribute)", string.Empty);

    public static AttributeDefinition DragonSlasherShieldDamageChance { get; } = new(new Guid("f2a8d5c7-1e9b-43f6-a2d8-7c4e1b9a6f3d"), "Dragon Slasher Shield Damage Chance (skill attribute)", string.Empty);

    public static AttributeDefinition DragonSlasherShieldDamageRate { get; } = new(new Guid("a4e2f8c1-9d6b-47a3-b5e2-1f8c6d3a9b4e"), "Dragon Slasher Shield Damage Rate (skill attribute)", string.Empty) { MaximumValue = 1f };

    /// <summary>Gets the damage bonus which belongs to each elemental resistance.</summary>
    public static IReadOnlyDictionary<AttributeDefinition, AttributeDefinition> ElementResistanceToDamageBonus { get; } = new Dictionary<AttributeDefinition, AttributeDefinition>
    {
        [IceResistance] = IceDamageBonus,
        [PoisonResistance] = PoisonDamageBonus,
        [LightningResistance] = LightningDamageBonus,
        [FireResistance] = FireDamageBonus,
        [EarthResistance] = EarthDamageBonus,
        [WindResistance] = WindDamageBonus,
        [WaterResistance] = WaterDamageBonus,
    };
}
