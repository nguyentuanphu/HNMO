// <copyright file="SplitSeasonSixMigratorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// Pure unit tests for <see cref="SplitSeasonSixMigrator"/> helpers, classification rules,
/// advisory lock separation, and <c>hnmo-state.json</c> splitting.
/// </summary>
[TestFixture]
public class SplitSeasonSixMigratorTests
{
    /// <summary>Verifies <see cref="SplitSeasonSixMigrator.EvaluateSkipConditions"/> covers every skip and proceed branch.</summary>
    /// <param name="splitEnabled">Whether split mode is enabled.</param>
    /// <param name="isSeasonSixRealm">Whether running as the Season 6.3 realm.</param>
    /// <param name="sourceHasLegacyWorld">Whether source has a legacy seeded world.</param>
    /// <param name="markerStatus">Existing ledger status or null.</param>
    /// <param name="expected">Expected <see cref="SplitSkipReason"/>.</param>
    [TestCase(false, true, true, null, SplitSkipReason.SplitDisabled)]
    [TestCase(false, true, true, SplitSeasonSixMigrator.StatusCompleted, SplitSkipReason.SplitDisabled)]
    [TestCase(true, false, true, null, SplitSkipReason.NotSeasonSixRealm)]
    [TestCase(true, false, false, null, SplitSkipReason.NotSeasonSixRealm)]
    [TestCase(true, true, false, null, SplitSkipReason.NoLegacyWorld)]
    [TestCase(true, true, false, SplitSeasonSixMigrator.StatusRolledBack, SplitSkipReason.NoLegacyWorld)]
    [TestCase(true, true, true, SplitSeasonSixMigrator.StatusCompleted, SplitSkipReason.AlreadyCompleted)]
    [TestCase(true, true, false, SplitSeasonSixMigrator.StatusCompleted, SplitSkipReason.AlreadyCompleted)]
    [TestCase(true, true, true, null, SplitSkipReason.None)]
    [TestCase(true, true, true, SplitSeasonSixMigrator.StatusRolledBack, SplitSkipReason.None)]
    [TestCase(true, true, true, SplitSeasonSixMigrator.StatusInProgress, SplitSkipReason.None)]
    [TestCase(true, true, false, SplitSeasonSixMigrator.StatusInProgress, SplitSkipReason.None)]
    [TestCase(true, true, true, SplitSeasonSixMigrator.StatusFailed, SplitSkipReason.None)]
    [TestCase(true, true, false, SplitSeasonSixMigrator.StatusFailed, SplitSkipReason.None)]
    public void EvaluateSkipConditionsMatchesPolicy(
        bool splitEnabled,
        bool isSeasonSixRealm,
        bool sourceHasLegacyWorld,
        string? markerStatus,
        SplitSkipReason expected)
    {
        Assert.That(
            SplitSeasonSixMigrator.EvaluateSkipConditions(splitEnabled, isSeasonSixRealm, sourceHasLegacyWorld, markerStatus),
            Is.EqualTo(expected));
    }

    /// <summary>Verifies shared-only feature keys are recognized accurately and realm features are preserved.</summary>
    /// <param name="feature">The feature key to classify.</param>
    /// <param name="expectedSharedOnly">Whether the key is shared-only.</param>
    [TestCase("accounts.softDelete", true)]
    [TestCase("accounts.purgedTombstones", true)]
    [TestCase("accounts.lastLogin", true)]
    [TestCase("bootstrap.nameDuplicates", true)]
    [TestCase("accountSafety.login", true)]
    [TestCase("activityLog.entry", false)]
    [TestCase("vip.dailyClaim", false)]
    [TestCase("Accounts.SoftDelete", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void IsSharedOnlyFeatureClassifiesKeysCorrectly(string? feature, bool expectedSharedOnly)
    {
        Assert.That(SplitSeasonSixMigrator.IsSharedOnlyFeature(feature), Is.EqualTo(expectedSharedOnly));
    }

    /// <summary>Verifies <see cref="SplitSeasonSixMigrator.BuildCopyFilterSql"/> returns exact filters for special tables and null otherwise.</summary>
    [Test]
    public void BuildCopyFilterSqlProducesExpectedPredicates()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                SplitSeasonSixMigrator.BuildCopyFilterSql("data", "CashShopCoinGrant"),
                Is.EqualTo("""WHERE "Reference" LIKE 'vipdaily:%'"""),
                "all of them, so that a day which was paid isn't paid again");

            var pfsFilter = SplitSeasonSixMigrator.BuildCopyFilterSql("hnmo", "player_feature_state");
            var afsFilter = SplitSeasonSixMigrator.BuildCopyFilterSql("hnmo", "archived_feature_state");
            Assert.That(pfsFilter, Is.Not.Null);
            Assert.That(afsFilter, Is.EqualTo(pfsFilter));
            Assert.That(pfsFilter, Does.StartWith("WHERE feature NOT IN ("));
            foreach (var excluded in SplitSeasonSixMigrator.SharedOnlyFeatures)
            {
                Assert.That(pfsFilter, Does.Contain($"'{excluded}'"));
            }

            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("data", "Account"), Is.Null);
            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("data", "AccountExternalLink"), Is.Null);
            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("data", "AssetOperation"), Is.Null);
            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("data", "GiftItemTag"), Is.Null);
            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("data", "GmCommandLog"), Is.Null);
            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("hnmo", "chat_log"), Is.Null);
            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("hnmo", "item_origin"), Is.Null);
            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("config", "GameConfiguration"), Is.Null);
            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("guild", "Guild"), Is.Null);
            Assert.That(SplitSeasonSixMigrator.BuildCopyFilterSql("friend", "Friend"), Is.Null);
        });
    }

    /// <summary>Verifies table copy classification excludes shared-only tables and respects <c>copyChatLog</c>.</summary>
    /// <param name="schema">Schema name.</param>
    /// <param name="table">Table name.</param>
    /// <param name="copyChatLog">Whether <c>hnmo.chat_log</c> copy is enabled.</param>
    /// <param name="expected">Expected inclusion.</param>
    [TestCase("admin", "AdminUser", true, false)]
    [TestCase("admin", "__EFMigrationsHistory", true, false)]
    [TestCase("public", "__EFMigrationsHistory", true, false)]
    [TestCase("public", "hnmo_login_ticket", true, false)]
    [TestCase("hnmo", "shared_plugin_setting", true, false)]
    [TestCase("hnmo", "hnmo_split_migration", true, false)]
    [TestCase("hnmo", "hnmo_split_migration_check", true, false)]
    [TestCase("hnmo", "one_time_job", true, false)]
    [TestCase("hnmo", "unknown_future_table", true, false)]
    [TestCase("data", "HnmoArenaAccount", true, false)]
    [TestCase("data", "HnmoArenaSchedule", true, false)]
    [TestCase("data", "HnmoArenaGuildXp", true, false)]
    [TestCase("data", "HnmoArenaFuture", true, false)]
    [TestCase("data", "HnmoOnlinePlayer", true, false)]
    [TestCase("data", "HnmoLicensedLogin", true, false)]
    [TestCase("data", "HnmoSeasonLogin", true, false)]
    [TestCase("data", "HnmoCrossWhisper", true, false)]
    [TestCase("data", "Account", true, true)]
    [TestCase("data", "AccountExternalLink", true, true)]
    [TestCase("data", "CashShopCoinGrant", true, true)]
    [TestCase("data", "AssetOperation", true, true)]
    [TestCase("data", "GiftItemTag", true, true)]
    [TestCase("data", "GmCommandLog", true, true)]
    [TestCase("config", "GameConfiguration", true, true)]
    [TestCase("guild", "Guild", true, true)]
    [TestCase("friend", "Friend", true, true)]
    [TestCase("hnmo", "player_feature_state", true, true)]
    [TestCase("hnmo", "archived_feature_state", true, true)]
    [TestCase("hnmo", "item_origin", true, true)]
    [TestCase("hnmo", "item_trace_event", true, true)]
    [TestCase("hnmo", "item_trace_meta", true, true)]
    [TestCase("hnmo", "chat_log", true, true)]
    [TestCase("hnmo", "chat_log", false, false)]
    public void ShouldCopyTableClassifiesTablesCorrectly(string schema, string table, bool copyChatLog, bool expected)
    {
        Assert.That(SplitSeasonSixMigrator.ShouldCopyTable(schema, table, copyChatLog), Is.EqualTo(expected));
    }

    /// <summary>
    /// Every table which a program of HNMO creates outside the migrations has its place: a table of the schema <c>hnmo</c>
    /// without one stops the move of every existing server, as <c>hnmo.one_time_job</c> did, and one of another schema
    /// would be left behind silently.
    /// </summary>
    [Test]
    public void EveryTableCreatedOutsideTheMigrationsHasItsPlace()
    {
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "server", "src", "Persistence")))
        {
            folder = folder.Parent;
        }

        Assert.That(folder, Is.Not.Null, "The source files weren't found.");
        string[] programs = [Path.Combine("server", "src"), Path.Combine("client", "web", "bridge"), Path.Combine("client", "web", "hostwindow"), Path.Combine("client", "web", "tray")];
        var separator = Path.DirectorySeparatorChar;
        var tables = programs
            .SelectMany(program => Directory.EnumerateFiles(Path.Combine(folder!.FullName, program), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{separator}obj{separator}", StringComparison.Ordinal) && !file.Contains($"{separator}Migrations{separator}", StringComparison.Ordinal))
            .SelectMany(file => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"CREATE\s+(?:UNLOGGED\s+)?TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?""*(\w+)""*\.""*(\w+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Select(match => (Schema: match.Groups[1].Value, Table: match.Groups[2].Value))
            .Distinct()
            .ToList();

        Assert.That(tables, Does.Contain(("hnmo", "one_time_job")).And.Contain(("data", "GiftItemTag")).And.Contain(("public", "hnmo_login_ticket")));
        var undecided = tables.Where(table => table.Schema switch
        {
            "hnmo" => !SplitSeasonSixMigrator.IsKnownHnmoTable(table.Table),
            "data" => false, // copied, except the shared ones named in SplitSeasonSixMigrator
            "admin" => false, // the accounts of the hosts stay in the shared database
            "public" => table.Table != "hnmo_login_ticket", // tickets of a few seconds
            _ => true,
        });
        Assert.That(undecided, Is.Empty, "Decide in SplitSeasonSixMigrator whether the rows move with Season 6.3 or stay in the shared database.");
    }

    /// <summary>Verifies <see cref="SplitSeasonSixMigrator.EvaluateReplicationRolePrivilege"/> enforces PG superuser or PG 15+ parameter grant.</summary>
    /// <param name="isSuperuser">Whether role is superuser.</param>
    /// <param name="serverVersionNum">Server version number.</param>
    /// <param name="hasParamSet">Whether SET privilege on session_replication_role is granted.</param>
    /// <param name="expected">Expected decision.</param>
    [TestCase(true, 140000, false, true)]
    [TestCase(false, 140000, true, false)]
    [TestCase(false, 150000, false, false)]
    [TestCase(false, 150000, true, true)]
    [TestCase(true, 160000, false, true)]
    public void EvaluateReplicationRolePrivilegeMatchesPostgresRules(bool isSuperuser, int serverVersionNum, bool hasParamSet, bool expected)
    {
        Assert.That(SplitSeasonSixMigrator.EvaluateReplicationRolePrivilege(isSuperuser, serverVersionNum, hasParamSet), Is.EqualTo(expected));
    }

    /// <summary>Verifies <see cref="SplitSeasonSixMigrator.FindColumnMismatch"/> catches missing columns and mismatched PostgreSQL types.</summary>
    [Test]
    public void FindColumnMismatchDetectsMissingAndTypeDrift()
    {
        var source = new List<(string Name, string UdtName, string DataType)>
        {
            ("Id", "uuid", "uuid"),
            ("Amount", "int4", "integer"),
        };
        var matching = new List<(string Name, string UdtName, string DataType)>
        {
            ("Id", "uuid", "uuid"),
            ("Amount", "int4", "integer"),
        };
        var wrongType = new List<(string Name, string UdtName, string DataType)>
        {
            ("Id", "uuid", "uuid"),
            ("Amount", "int8", "bigint"),
        };
        var missingCol = new List<(string Name, string UdtName, string DataType)>
        {
            ("Id", "uuid", "uuid"),
        };

        Assert.Multiple(() =>
        {
            Assert.That(SplitSeasonSixMigrator.FindColumnMismatch(source, matching), Is.Null);
            Assert.That(SplitSeasonSixMigrator.FindColumnMismatch(source, wrongType), Does.Contain("Amount").And.Contain("int4").And.Contain("int8"));
            Assert.That(SplitSeasonSixMigrator.FindColumnMismatch(source, missingCol), Does.Contain("missing column").And.Contain("Amount"));
        });
    }

    /// <summary>Verifies <see cref="SplitSeasonSixMigrator.ValidateStateFile"/> rejects corrupt JSON before copying and skips when target exists.</summary>
    [Test]
    public void ValidateStateFileRejectsInvalidJsonAndAllowsCopyCommittedStatus()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"hnmo-split-val-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var sourcePath = Path.Combine(tempRoot, "hnmo-state.json");
            File.WriteAllText(sourcePath, "{not-valid-json");
            Assert.Catch<System.Text.Json.JsonException>(() => SplitSeasonSixMigrator.ValidateStateFile(tempRoot));

            File.WriteAllText(sourcePath, "[1,2,3]");
            Assert.Throws<InvalidDataException>(() => SplitSeasonSixMigrator.ValidateStateFile(tempRoot));

            File.WriteAllText(sourcePath, """{"ok":true}""");
            Assert.DoesNotThrow(() => SplitSeasonSixMigrator.ValidateStateFile(tempRoot));
            Assert.That(SplitSeasonSixMigrator.StatusCopyCommitted, Is.EqualTo("copy_committed"));
            Assert.That(
                SplitSeasonSixMigrator.EvaluateSkipConditions(splitEnabled: true, isSeasonSixRealm: true, sourceHasLegacyWorld: true, SplitSeasonSixMigrator.StatusCopyCommitted),
                Is.EqualTo(SplitSkipReason.None));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>Verifies <see cref="SplitSeasonSixMigrator.AdvisoryLockPurpose"/> and derived lock key differ from bootstrap and k4-baseline.</summary>
    [Test]
    public void AdvisoryLockPurposeAndKeyAreDistinct()
    {
        const string connStr = "Host=localhost;Port=55432;Database=hnmo;Username=postgres;Password=admin";
        var splitKey = PostgresBootstrap.ComputeAdvisoryLockKey(connStr, SplitSeasonSixMigrator.AdvisoryLockPurpose);
        var bootstrapKey = PostgresBootstrap.ComputeAdvisoryLockKey(connStr, "bootstrap");
        var baselineKey = PostgresBootstrap.ComputeAdvisoryLockKey(connStr, "k4-baseline");

        Assert.Multiple(() =>
        {
            Assert.That(SplitSeasonSixMigrator.MigrationId, Is.EqualTo("hnmo->hnmo_s6:v1"));
            Assert.That(SplitSeasonSixMigrator.AdvisoryLockPurpose, Is.EqualTo("split-s6-migration"));
            Assert.That(splitKey, Is.Not.EqualTo(bootstrapKey));
            Assert.That(splitKey, Is.Not.EqualTo(baselineKey));
            Assert.That(splitKey, Is.EqualTo(PostgresBootstrap.ComputeAdvisoryLockKey("Host=LOCALHOST;Port=55432;Database=HNMO;", SplitSeasonSixMigrator.AdvisoryLockPurpose)));
        });
    }

    /// <summary>Season 6.3 keeps its worlds list when it gets a file of its own; the Shared Host's stays, and a list Season 6.3 already has is never replaced.</summary>
    [Test]
    public void SplitWorldsFileCopiesOnceAndKeepsBothLists()
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-split-worlds-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(save);
        try
        {
            var source = Path.Combine(save, "hnmo-worlds.json");
            var target = Path.Combine(save, "s6", "hnmo-worlds.json");
            Assert.That(SplitSeasonSixMigrator.SplitWorldsFile(save), Is.False, "there is no list yet");

            File.WriteAllText(source, "[1]");
            Assert.That(SplitSeasonSixMigrator.SplitWorldsFile(save), Is.True);
            Assert.That(File.ReadAllText(target), Is.EqualTo("[1]"));

            File.WriteAllText(target, "[1,2]");
            Assert.That(SplitSeasonSixMigrator.SplitWorldsFile(save), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(File.ReadAllText(source), Is.EqualTo("[1]"));
                Assert.That(File.ReadAllText(target), Is.EqualTo("[1,2]"));
                Assert.That(Directory.GetFiles(Path.Combine(save, "s6")), Has.Length.EqualTo(1), "no temporary file is left");
            });
        }
        finally
        {
            Directory.Delete(save, recursive: true);
        }
    }

    /// <summary>Verifies <see cref="SplitSeasonSixMigrator.SplitStateFile(string)"/> copies without deleting source, removes <c>s9Events</c>, and is idempotent.</summary>
    [Test]
    public void SplitStateFileCopiesExcludesS9EventsAndIsIdempotent()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-split-state-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            var sourcePath = Path.Combine(tempRoot, "hnmo-state.json");
            var targetPath = Path.Combine(tempRoot, "s6", "hnmo-state.json");

            Assert.That(SplitSeasonSixMigrator.SplitStateFile(tempRoot), Is.False, "Missing source returns false.");

            const string originalJson = """
                {
                  "events": { "bloodCastle": true },
                  "s9Events": { "acheronGuardian": true },
                  "market": { "listings": 3 }
                }
                """;
            File.WriteAllText(sourcePath, originalJson);

            var firstCopy = SplitSeasonSixMigrator.SplitStateFile(tempRoot);
            Assert.Multiple(() =>
            {
                Assert.That(firstCopy, Is.True);
                Assert.That(File.Exists(sourcePath), Is.True, "Source state file must never be deleted.");
                Assert.That(File.Exists(targetPath), Is.True);

                var sourceObj = JsonNode.Parse(File.ReadAllText(sourcePath))!.AsObject();
                Assert.That(sourceObj.ContainsKey("s9Events"), Is.True, "Source must remain unmodified.");

                var targetObj = JsonNode.Parse(File.ReadAllText(targetPath))!.AsObject();
                Assert.That(targetObj.ContainsKey("s9Events"), Is.False, "s9Events must be excluded from s6 state file.");
                Assert.That(targetObj.ContainsKey("events"), Is.True);
                Assert.That(targetObj.ContainsKey("market"), Is.True);
            });

            // Mutate target and confirm second call is idempotent and does not overwrite.
            File.WriteAllText(targetPath, """{ "preserved": true }""");
            var secondCopy = SplitSeasonSixMigrator.SplitStateFile(tempRoot);
            Assert.Multiple(() =>
            {
                Assert.That(secondCopy, Is.False);
                Assert.That(File.ReadAllText(targetPath), Does.Contain("preserved"));
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies <see cref="WorldDataMove.Failed"/> classifies filesystem permission errors into
    /// <see cref="WorldDataMoveReason.FolderNoRights"/> with only the relative folder name inside the server folder.
    /// </summary>
    [Test]
    public void SplitStateFileFailureMapsToFolderNoRightsWithRelativeFolder()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-folder-rights-test-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(tempRoot, "save");
        var s6Dir = Path.Combine(saveDir, "s6");
        Directory.CreateDirectory(s6Dir);
        File.WriteAllText(Path.Combine(saveDir, "hnmo-state.json"), """{"sections":{"onboarding":{"ActivatedAtUtc":"2026-12-20T00:00:00Z"}}}""");

        try
        {
            UnauthorizedAccessException? caught = null;
            if (OperatingSystem.IsWindows())
            {
                var identity = WindowsIdentity.GetCurrent().User!;
                var rule = DenyWriteWindows(s6Dir, identity);
                try
                {
                    SplitSeasonSixMigrator.SplitStateFile(saveDir);
                }
                catch (UnauthorizedAccessException ex)
                {
                    caught = ex;
                }
                finally
                {
                    RestoreWriteWindows(s6Dir, rule);
                }
            }
            else
            {
                File.SetUnixFileMode(s6Dir, UnixFileMode.None);
                try
                {
                    SplitSeasonSixMigrator.SplitStateFile(saveDir);
                }
                catch (UnauthorizedAccessException ex)
                {
                    caught = ex;
                }
                finally
                {
                    File.SetUnixFileMode(s6Dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }

            Assert.That(caught, Is.Not.Null, "Writing into denied save/s6 must fail with UnauthorizedAccessException.");
            var result = WorldDataMove.Failed(caught!, saveDir);
            Assert.Multiple(() =>
            {
                Assert.That(result.Ok, Is.False);
                Assert.That(result.Reason, Is.EqualTo(WorldDataMoveReason.FolderNoRights));
                Assert.That(result.Detail, Is.EqualTo("save/s6"));

                var movedNested = WorldDataMove.Failed(new UnauthorizedAccessException("Access to the path '/srv/host/save/s6/moved' is denied."), "/srv/host/save");
                Assert.That(movedNested.Reason, Is.EqualTo(WorldDataMoveReason.FolderNoRights));
                Assert.That(movedNested.Detail, Is.EqualTo("save/s6/moved"));

                var fallback = WorldDataMove.Failed(new UnauthorizedAccessException("denied"), saveDir);
                Assert.That(fallback.Reason, Is.EqualTo(WorldDataMoveReason.FolderNoRights));
                Assert.That(fallback.Detail, Is.EqualTo("save"));
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static FileSystemAccessRule DenyWriteWindows(string directoryPath, IdentityReference identity)
    {
        var rule = new FileSystemAccessRule(
            identity,
            FileSystemRights.WriteData | FileSystemRights.CreateFiles | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Deny);
        var info = new DirectoryInfo(directoryPath);
        var security = info.GetAccessControl();
        security.AddAccessRule(rule);
        info.SetAccessControl(security);
        return rule;
    }

    [SupportedOSPlatform("windows")]
    private static void RestoreWriteWindows(string directoryPath, FileSystemAccessRule rule)
    {
        var info = new DirectoryInfo(directoryPath);
        var security = info.GetAccessControl();
        security.RemoveAccessRule(rule);
        info.SetAccessControl(security);
    }
}
