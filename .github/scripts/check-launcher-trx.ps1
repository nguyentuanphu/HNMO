<#
.SYNOPSIS
Validates the HNMO.Launcher.Tests TRX report for CI.

.DESCRIPTION
Fails when:
1. No tests ran (total == 0 or executed == 0),
2. Any test failed or did not pass (failed > 0 or non-Passed/NotExecuted outcome), or
3. Any skipped (NotExecuted) test is not on the explicit allowlist with its reason.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$TrxPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $TrxPath)) {
    Write-Error "TRX file not found: $TrxPath"
    exit 1
}

[xml]$trx = Get-Content -LiteralPath $TrxPath -Encoding UTF8
$counters = $trx.TestRun.ResultSummary.Counters
if ($null -eq $counters) {
    Write-Error "TRX ResultSummary.Counters element is missing."
    exit 1
}

[int]$total = $counters.total
[int]$executed = $counters.executed
[int]$passed = $counters.passed
[int]$failed = $counters.failed
[int]$errorCount = if ($counters.error) { [int]$counters.error } else { 0 }
[int]$timeout = if ($counters.timeout) { [int]$counters.timeout } else { 0 }
[int]$aborted = if ($counters.aborted) { [int]$counters.aborted } else { 0 }

if ($total -le 0 -or $executed -le 0) {
    Write-Error "Launcher test gate failed: no tests executed (total=$total, executed=$executed)."
    exit 1
}

if ($failed -gt 0 -or $errorCount -gt 0 -or $timeout -gt 0 -or $aborted -gt 0) {
    Write-Error "Launcher test gate failed: failed=$failed, error=$errorCount, timeout=$timeout, aborted=$aborted."
    exit 1
}

# Explicit allowlist of skipped (Outcome="NotExecuted") tests in HNMO.Launcher.Tests on a plain Windows runner.
$allowedSkipped = [ordered]@{
    'HNMO.Launcher.Tests.CustomDatabaseNameRealPostgresTests.CustomDatabaseName_FreshAndUpdated_FourRealms_LaunchBackupAndRestore_WorkWithRealPostgres' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.CustomDatabaseNameRealPostgresTests.CrossDatabaseNameRestore_RemapsHnmoAndCustomBackups_AndPreservesDefaultMismatchRefusal_WithRealPostgres' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.CustomDatabaseNameRealPostgresTests.CrossDatabaseNameRestore_RemapsHnmoAndCustomBackups_AndPreservesDefaultMismatchRefusal_WithRealPostgres' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.BackupRestoreMultiDbRealPostgresTests.BackupOfAllFourRealms_ListsThemAndRestoresEveryOneAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.BackupRestoreMultiDbRealPostgresTests.FailedRestoreOnSecondDatabase_ClassicDbIncluded_RollsBackFirstDbSaveFilesAndDropsNewlyCreatedDbAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.BackupRestoreMultiDbRealPostgresTests.OldBackupWithoutSeasonNine_IsRefusedUntilTheHostRestoresAnywayAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.ADatabaseWhichIsEndingIsStartedAgainAsync(False)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.ADatabaseWhichIsEndingIsStartedAgainAsync(True)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.AFullDatabaseWithNoFreeConnectionIsTreatedAsRunningAtOnceAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.ANewSaveFolderRunsWithTheLimitAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.AnExistingClusterAllowsPreparedTransactionsAndSurvivesLeftoverAcrossRestartAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.AnExistingSaveFolderGetsTheLimitAtItsNextStartAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.AStillRunningDatabaseGivesItsOwnLimitToTheServersAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.StalePidOfAnotherProgramStartsWithoutWaitingAsync(False)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.StalePidOfAnotherProgramStartsWithoutWaitingAsync(True)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.StuckShuttingDownDatabaseThrowsPlainErrorAtAnswerTimeoutAsync(False)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.DatabaseConnectionLimitTests.StuckShuttingDownDatabaseThrowsPlainErrorAtAnswerTimeoutAsync(True)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.MultiRealmRealPostgresAndConcurrencyTests.RealPostgres_CancelledInitdb_MissingAndEmptyTarget_LeavesTargetCleanZeroStagingAndRecoversAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.MultiRealmRealPostgresAndConcurrencyTests.RealPostgres_DamagedRescueCopyChangesNothingAndUnreadableBackupIsNoSuccessAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.MultiRealmRealPostgresAndConcurrencyTests.RealPostgres_EnsureRunning_AllFourRealmDbs_ConnectionLimits_GracefulStop_And_RestartRecoveryAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.MultiRealmRealPostgresAndConcurrencyTests.RealPostgres_MultiRealmLifecycle_KeepsPostgresAliveAcrossRealmRestartAndStopsCleanlyAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.MultiRealmRealPostgresAndConcurrencyTests.RealPostgres_PreExistingNonEmptyDatabaseWithoutPgVersion_PreservesFilesUntouchedAndFailsWithBilingualErrorAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.MultiRealmRealPostgresAndConcurrencyTests.RealPostgres_RescueAfterAPowerCutAsync(False)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.MultiRealmRealPostgresAndConcurrencyTests.RealPostgres_RescueAfterAPowerCutAsync(True)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.MultiRealmRealPostgresAndConcurrencyTests.RealPostgres_StopDuringActiveBoot_CleansPostgresAndRecoversCleanlyOnRestartAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.MultiRealmRealPostgresAndConcurrencyTests.RealPostgres_UnfinishedSnapshotWithoutManifestAndInProgressBlockingAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_EmptySeasonStaysOffAndOldOnesRunAtTwoStartsAsync("","s6,s9","s6")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_EmptySeasonStaysOffAndOldOnesRunAtTwoStartsAsync("classic","s9,classic","classic")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_EmptySeasonStaysOffAndOldOnesRunAtTwoStartsAsync("s6,s9","s6,s9,arena","s6,s9")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_EmptySeasonStaysOffAndOldOnesRunAtTwoStartsAsync("s6,s9,arena","s6,s9,arena,classic","s6,s9,arena")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_EmptySeasonStaysOffAndOldOnesRunAtTwoStartsAsync("s9","s6,s9","s9")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_FirstBoot_Pre108EmptyDatabases_GrantsSeasonSixOnlyAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_FirstBoot_Pre108S6ClassicArenaPopulated_AdmitsAllThreeAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_FirstBoot_Pre108S6PopulatedClassicEmptyNoS9_GrantsSeasonSixOnlyAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_FirstBoot_Pre108S6S9ArenaPopulated_ProbesAfterDbStartAndAdmitsAllThreeAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_ASeasonWhosePortIsTakenIsNamedAsync(False)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_ASeasonWhosePortIsTakenIsNamedAsync(True)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_NotReadyWhileASeasonDoesNotStartAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.BackupRestoreMultiDbRealPostgresTests.BackupDuringPurchases_CoinsAndItemsAgreeAfterRestoreAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.BackupRestoreMultiDbRealPostgresTests.OpenCoinChange_BackupIsStillMadeAndSaysSoAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.BackupRestoreMultiDbRealPostgresTests.RestoreSettlesOpenCoinChangesFirstAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.BackupRestoreMultiDbRealPostgresTests.LauncherStart_SettlesStoppedSeasonAndOldLoginCoinLeftoversBeforeLaunchAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_ASeasonTakenOutByTheDataCheckNeverStartsAsync("arena","s6,arena","s6")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_ASeasonTakenOutByTheDataCheckNeverStartsAsync("classic","s6,classic","s6")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_ASeasonTakenOutByTheDataCheckNeverStartsAsync("s6","s6,arena","")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_ASeasonTakenOutByTheDataCheckNeverStartsAsync("s6","s6,s9","s9")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.Pre108UpgradeFirstBootAdmissionTests.RealPostgres_ASeasonTakenOutByTheDataCheckNeverStartsAsync("s9","s6,s9","s6")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ABackupBringsItsModeBackAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.AClosedSeasonIsSaidAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ADatabaseWhichWaitsInACopyIsntCreatedAgainAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ANewInstallationBeginsInTheNewModeAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ARefusedWayBackChangesNothingAsync("crash")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ARefusedWayBackChangesNothingAsync("disk-full")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ASeasonWhichIsOffIsMovedWhenItIsSwitchedOnAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.AStoppedStartIsNoTryAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.AnInterruptedWayBackGoesOnAsync(1)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.AnInterruptedWayBackGoesOnAsync(3)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.AnUnreadableRecordKeepsTheSeasonClosedAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.AnUpdateWhichIsTakenBackChangesNothingAsync(False)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.AnUpdateWhichIsTakenBackChangesNothingAsync(True)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.OnlyOldWorldsAreListedAndDeletedAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.SwitchingTheSeasonOnWaitsForTheConfirmedUpdateAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheDataIsMovedBeforeTheGamesOpenAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheHostCanBringTheDataBackAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheMoveWaitsForTheConfirmedUpdateAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ThePagesSayThatTheDataIsMovedAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheRecordInTheDatabaseDecidesAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.WithoutSuccessTheGamesOpenInTheOldModeAsync("crash","failed")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.WithoutSuccessTheGamesOpenInTheOldModeAsync("open-coin-transfers","open-coin-transfers")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.WithoutTheSharedHostTheGamesOpenInTheOldModeAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.WithoutTwoStepCommitsTheOldModeStaysAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ACrashBeforeTheChangeOpensTheSeasonsAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ALoginNameIsChangedBeforeAnySeasonOpensAsync(False)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ALoginNameIsChangedBeforeAnySeasonOpensAsync(True)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ARestoredBackupEndsAnInterruptedChangeAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.NoSeasonOpensWithAHalfChangedLoginNameAsync("damaged","loginRenamesDamaged")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.NoSeasonOpensWithAHalfChangedLoginNameAsync("running","loginRenameUnfinished")' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.WithoutABackupTheOldLoginNameStaysAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.ReturnedDataStaysAlsoWithoutItsNoteAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheDataIsMovedAlsoWithoutItsFileAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.WithoutItsFileTheWayBackDoesntBeginAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheInstallerSeesAnUpdateWithoutSeasonSixAsync(True,False,True,1)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheInstallerSeesAnUpdateWithoutSeasonSixAsync(True,False,False,1)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheInstallerSeesAnUpdateWithoutSeasonSixAsync(False,True,True,3)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheInstallerSeesAnUpdateWithoutSeasonSixAsync(False,True,False,3)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheInstallerSeesAnUpdateWithoutSeasonSixAsync(True,True,False,1)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.TheInstallerSeesAnUpdateWithoutSeasonSixAsync(True,True,False,5)' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.WorldDataMoveRealPostgresTests.WithoutItsDatabaseTheMoveStopsAndTheGamesOpenAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'LocalPortProbeTests.AClosedPortNeverLooksOpenAsync' = 'Linux only (it reads the port settings of Linux); covered in the job test of server-tests.yml.'
    'LocalPortProbeTests.AConnectionToItselfIsResetAndLeavesThePortFree' = 'Linux only (it reads the port settings of Linux); covered in the job test of server-tests.yml.'
    'PortReservationTests.AConnectionNeverGetsAHeldPortButAServerDoes' = 'Linux only (it reads the port settings of Linux); covered in the job test of server-tests.yml.'
    'PortReservationTests.APortInUseIsHeldLater' = 'Linux only (it reads the port settings of Linux); covered in the job test of server-tests.yml.'
    'PortReservationTests.ChangedPortsAreHeldAtTheNextStart' = 'Linux only (it reads the port settings of Linux); covered in the job test of server-tests.yml.'
    'PortReservationTests.ThePortsOfAllSeasonsAreHeld' = 'Linux only (it reads the port settings of Linux); covered in the job test of server-tests.yml.'
    'HNMO.Launcher.Tests.RealmLifecycleControlTests.RealPostgres_LauncherRestartsPreserveDataAndStopCleanlyAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.SeasonAdmissionIntegrationTests.RealPostgresAdmissionAndTopologyForS9OnlyClassicOnlyAndHubLinkedAllFourAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered when PostgreSQL binaries are provided.'
    'HNMO.Launcher.Tests.SeasonDatabaseLoginRealPostgresTests.RealPostgres_StartGame_UsesPerSeasonLogins_StripsAdminVars_And_HandlesBackupRestoreAndFallbackAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.SeasonDatabaseLoginRealPostgresTests.RealPostgres_DumpWithGrants_RestoresIntoSecondEmptyClusterAndStartsWithScopedLoginsAsync' = 'Requires HNMO_TEST_POSTGRES_BIN (real PostgreSQL binaries); covered in the job launcher-postgres of server-tests.yml.'
    'HNMO.Launcher.Tests.ObfuscatedBridgeJsonTests.ObfuscatedBridge_ControlStatusAndSummary_Return200WithValidJsonAsync' = 'Requires obfuscar.console global tool; covered in the package workflow (hnmo-package.yml).'
    'HNMO.Launcher.Tests.ObfuscatedSignedSmokeTests.ObfuscatedSignedThreeRealmAndUpdateSmoke_PassesWhenEnabled' = 'Requires HNMO_RUN_OBFUSCATED_SMOKE=1 and the signed/obfuscated package; covered in hnmo-package.yml.'
}

$unitTests = @{}
foreach ($u in $trx.TestRun.TestDefinitions.UnitTest) {
    $unitTests[$u.id] = "$($u.TestMethod.className).$($u.TestMethod.name)"
}

$results = @($trx.TestRun.Results.UnitTestResult)
if ($results.Count -eq 0) {
    Write-Error "Launcher test gate failed: no UnitTestResult entries found in TRX."
    exit 1
}

$nonPassing = [System.Collections.Generic.List[string]]::new()
$unlistedSkipped = [System.Collections.Generic.List[string]]::new()
$allowlistedSkipped = [System.Collections.Generic.List[string]]::new()

foreach ($r in $results) {
    $fqn = if ($unitTests.ContainsKey($r.testId)) { $unitTests[$r.testId] } else { [string]$r.testName }
    if ($r.outcome -eq 'Passed') {
        continue
    }
    if ($r.outcome -eq 'NotExecuted') {
        if ($allowedSkipped.Contains($fqn)) {
            $allowlistedSkipped.Add($fqn)
        }
        else {
            $unlistedSkipped.Add($fqn)
        }
        continue
    }
    $nonPassing.Add("$fqn (outcome=$($r.outcome))")
}

if ($nonPassing.Count -gt 0) {
    Write-Error ("Launcher test gate failed: non-passing test(s):`n - " + ($nonPassing -join "`n - "))
    exit 1
}

if ($unlistedSkipped.Count -gt 0) {
    Write-Error ("Launcher test gate failed: unlisted skipped test(s):`n - " + ($unlistedSkipped -join "`n - "))
    exit 1
}

Write-Host "Launcher test gate passed: total=$total, executed=$executed, passed=$passed, failed=$failed, allowlisted_skipped=$($allowlistedSkipped.Count)."
