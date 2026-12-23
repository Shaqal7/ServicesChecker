# SC-1: scenariusze S1–S40 (W3)

Gałąź `feat/sc-1-funkcje-konfigurowalne`, zakres `c9eb06c..0dbd5a0`. Testy z tej fali sprawdzają istniejący kod; kod produktu bez zmian. Dwa znalezione GAP (S1, S32) zamknęła fala poprawek W3 (niżej, sekcja „GAP”).

Skróty plików: `Dep` = `tests/ServicesChecker.Infrastructure.Tests/Operations/DeploymentServiceTests.cs`, `Fetch` = `.../Operations/PackageFetchServiceTests.cs`, `E2E` = `.../Infrastructure.Tests/Scenarios/ScenarioE2ETests.cs`, `UI` = `tests/ServicesChecker.UI.Tests/Scenarios/ScenarioUiTests.cs`, `Mcp` = `tests/ServicesChecker.Mcp.Tests/Integration/McpScenarioTests.cs`, `Exe` = `.../Integration/McpExecutableTests.cs`, `Tool` = `tests/ServicesChecker.Mcp.Tests/McpToolServiceTests.cs`.

| # | kryterium | test (plik:nazwa) | nowy/istniejący | wynik |
|---|---|---|---|---|
| S1 | AC1 profil polem / zmienną | UI:S1_ProfileSetInTheField_AllFourListsAreMergedWithTheirOrigin; Mcp:S1_ProfileFromTheVariable_GetStatusMergesProfileAndLocalItemsWithOrigin | nowy; regresja `get_status`: Tool:S1_GetStatus_ListsLogFilesWithPathAndOriginWithoutReadingThem | PASS (`get_status` od aa69d39) |
| S2 | AC1 pole i zmienna | Mcp:S2_FieldAndVariableBothSet_GetStatusUsesTheVariable; UI:S2_FieldAndVariableBothSet_TheVariableWinsAndTheScreenShowsIt | nowy | PASS |
| S3 | AC1 profil niedostępny | Mcp:S3_ProfileBecomesUnreachable_TheCopyIsUsed_AndWithoutACopyOnlyTheLocalItems | nowy | PASS |
| S4 | AC1 profil uszkodzony / nowszy | Mcp:S4_BrokenOrNewerProfile_IsTreatedAsUnavailableAndDoesNotOverwriteTheCopy (2 przypadki) | nowy | PASS |
| S5 | AC1 wpis niepoprawny / zdublowany | Mcp:S5_InvalidAndDuplicateEntries_AreRejectedWithAReason_AndTheRestWorks | nowy | PASS |
| S6 | AC1 stary `settings.json` | UI:S6_SettingsFileFromBeforeTheChange_GetsDefaultsAndKeepsItsOldFieldsWhenSaved | nowy | PASS |
| S7 | AC2 tryby wyboru i akcji | Fetch:Fetch_NewestFolder_CopiesFolderWithLatestCreationTime, Fetch_NewestFolderWithInner_ExtractsMatchingZipFromPickedFolder, Fetch_NewestFile_ExtractsNewestZipByModificationTime, Fetch_NewestFileWithCopy_CopiesThePickedFileIntoTarget, Fetch_WholeFolder_CopiesTheWholeDirectory | istniejący | PASS |
| S8 | AC2 udział niedostępny | Fetch:FetchAll_OneSourceUnavailable_OtherSourcesAreFetched, Fetch_SourceUnavailable_FailsWithTheDirectoryAndKeepsPrevious | istniejący | PASS |
| S9 | AC2 pusty katalog | Fetch:Fetch_EmptySourceDirectory_FailsWithNoMatchingItemsAndKeepsPrevious | istniejący | PASS |
| S10 | AC2 ZIP uszkodzony / `..\` | Fetch:Fetch_CorruptedZip_FailsRemovesStagingAndKeepsPrevious i teoria z wpisami `..\evil.txt` (Fetch, ok. linii 296) | istniejący | PASS |
| S11 | AC2 anulowanie | Fetch:Fetch_CancelledDuringCopy_KeepsPreviousAndRemovesStaging | istniejący | PASS |
| S12 | AC2 już pobrana / `force` | Fetch:Fetch_SameIdentity_IsUpToDateWithoutCopying_AndForceCopiesAgain | istniejący | PASS |
| S13 | AC2 `packagesRoot` / `target` | Fetch:Fetch_PackagesRootNotSet_FailsWithoutChanges, Fetch_AbsoluteTarget_FailsWithoutChanges i teoria `..\outside` | istniejący | PASS |
| S14 | AC3 pełne wdrożenie | Dep:S14_Deploy_FullDeployment_...; E2E:S14_Deploy_PackageFromZipWithARealEndpoint_EndsWithSuccessAfterTheEndpointAnswers (prawdziwy HTTP, ZIP, pliki konfiguracji) | istniejący + nowy | PASS |
| S15 | AC3 brak usługi / uprawnień | Mcp:S15_DeploymentStoppingAServiceThatDoesNotExist_FailsBeforeAnyChange (prawdziwy menedżer usług); Dep:S15_Deploy_NoRightsToControlAService_... (atrapa) | nowy + istniejący | PASS |
| S16 | AC3 usługa się nie zatrzymuje | Dep:S16_Deploy_ServiceDoesNotStopButItsProcessIsKilled_Succeeds (prawdziwy proces), S16_..._WithoutKillList_... | istniejący | PASS |
| S17 | AC3 plik zablokowany | Dep:S17_Deploy_FileLockedDuringCopy_RollsBackAndStartsServices | istniejący | PASS |
| S18 | AC3 `postDeploy` błąd / limit | Dep:S18_Deploy_PostDeployCommandFails_..., S18_Deploy_PostDeployCommandTimesOut_... | istniejący | PASS |
| S19 | AC3 plik porównywany | Dep:S19_Deploy_ComparedFileDiffers_..., S19_Deploy_ComparedFileMissingInInstallation_... | istniejący | PASS |
| S20 | AC3 ta sama paczka / `force` | Dep:S20_Deploy_SamePackageAlreadyDeployed_..., S20_Deploy_SamePackageWithForce_DeploysAgain | istniejący | PASS |
| S21 | AC3 źródło niepobrane | Dep:S21_Deploy_SourceNotFetched_FailsAskingToFetchFirst | istniejący | PASS |
| S22 | AC3 usługa nie startuje / endpoint milczy | Dep:S22_Deploy_ServiceDoesNotStart_...; E2E:S22_Deploy_EndpointAcceptsButNeverAnswers_EndsWithAWarningNamingTheAddress | istniejący + nowy | PASS |
| S23 | AC3 plik zniknął / lokalny | Dep:S23_Deploy_FileGoneFromPackage_IsMovedToTheBackup, S23_Deploy_LocalFileOutsideTheManifest_IsUntouched | istniejący | PASS |
| S24 | AC3 retencja, uszkodzony stan | Dep:S24_Deploy_MoreBackupsThanKeepBackups_..., S24_Deploy_CorruptedState_IsNotSkippedAndWarns, ..._DoesNotCleanUpByManifest | istniejący | PASS |
| S25 | AC4 przywrócenie / bez kopii | Dep:S25_Rollback_AfterDeploy_..., S25_Rollback_WithoutBackup_FailsWithoutChanges | istniejący | PASS |
| S26 | AC5 „Aktualizuj” | Dep:S26_Update_...; E2E:S26_Update_NewZipOnTheShare_FetchesAndDeploys_ThenReportsNoChange | istniejący + nowy | PASS |
| S27 | AC6 GUI + MCP / zabity proces | Mcp:S27_McpDeploymentRunning_TheGuiSideIsRefused_AndRunsAfterItEnded, S27_GuiSideDeploymentRunning_TheMcpCallIsRefusedAsOperationInProgress, S27_McpProcessKilledDuringADeployment_TheLockIsFree | nowy | PASS |
| S28 | AC7 siedem narzędzi, czysty stdout | Exe:S28_SessionWithMcpClient_..., S28_S29_SessionWithoutGui_... | istniejący | PASS |
| S29 | AC7 zła nazwa / brak konfiguracji / uprawnień | Exe:S28_S29_..., S29_WithoutAnyConfiguration_...; Tool:S29_StopService_WithoutRights_ReturnsToolErrorWithReason (atrapa) | istniejący | PASS |
| S30 | AC8 stany zakładek | raport wizualny W3 (poza repo: `sesje/2026-12-16/SC-1/raporty/W3-visual.md`) | istniejący (wizualny) | PASS wg raportu; uwagi niżej |
| S31 | AC9 tryby Dockera | UI:S31_DockerSwitchedOffOrMissing_HidesDockerAndStartsNoDockerCommand, S31_DockerDaemonNotRunning_ShowsAMessageInsteadOfAnEmptyList (zapis wywołań `docker`, bez prawdziwego Dockera) | nowy | PASS |
| S32 | AC10 aktualizacja / działający `--mcp` | E2E:S32_UpdateScript_CopiesTheNewRelease_AndLeavesProtectedFilesLogsAndLocksUntouched (skrypt i `robocopy` naprawdę); Mcp:S32_UpdateWhileAnMcpServerRuns_IsBlockedWithItsProcessIdAndNoScriptIsWritten | nowy; E2E:S32 obejmuje paczkę z `logs` i `locks`, do tego `UpdateProtectionTests.Script_ExcludesLogsAndLocksOfThePackage` | PASS (od ad64165) |
| S33 | AC11 CI | brak testu; statycznie `.github/workflows/ci.yml` | — | CI: do sprawdzenia przez Tomka w Actions |
| S34 | AC12 czystość | `org-grep.sh` (poza repo) i ten sam wzorzec na komunikatach commitów | — | PASS: diff 0 trafień, komunikaty 0 trafień |
| S35 | AC3 wykluczenia | Dep:S35_Deploy_ManifestFileLaterExcludedOrCompared_IsUntouched, S35_..._NoFilesLeftAfterExclusions_..., S35_..._ExcludedFileStillInThePackage_... | istniejący | PASS |
| S36 | AC3 błąd kopii / cofnięcia | Dep:S36_Deploy_BackupFails_..., S36_Deploy_RollbackFails_... | istniejący | PASS |
| S37 | AC3 zabity w trakcie kopii | Dep:S37_Deploy_ProcessKilledDuringCopy_NextDeployRefusesAndRollbackRestoresTheStateBefore | istniejący | PASS |
| S38 | AC3 ponowienie po błędzie komendy | Dep:S38_Deploy_RetryAfterFailedCommandSucceeds_RollbackReturnsToTheVersionBeforeTheFirstAttempt | istniejący | PASS |
| S39 | AC4 skopiowany plik porównywany | Dep:S39_Rollback_AfterDeployCopiedAMissingComparedFile_RemovesIt | istniejący | PASS |
| S40 | AC7 stdout/stdin komendy, koniec sesji | Exe:S40_PostDeployThatWritesStdoutAndReadsStdin_..., S40_ClientEndsTheSessionDuringDeploy_... | istniejący | PASS |

## GAP

Brak otwartych. Zamknięte w fali poprawek W3:

1. **S1 (`get_status`), zamknięty w aa69d39.** `get_status` nie pokazywał plików logów. Teraz wypisuje nazwę, ścieżkę i pochodzenie każdego, bez treści. Testy: `McpToolServiceTests.S1_GetStatus_ListsLogFilesWithPathAndOriginWithoutReadingThem`, `McpScenarioTests.S1_ProfileFromTheVariable_GetStatusMergesProfileAndLocalItemsWithOrigin` — PASS. Specyfikacja 5.8 nadal nie wymienia logów.
2. **S32 (`logs` w paczce release), zamknięty w ad64165.** `/XD` dostawał ścieżki katalogów instalacji, a `robocopy` dopasowuje je do źródła, więc `logs` z paczki nadpisywał pliki użytkownika. Teraz wykluczane są katalogi `logs` i `locks` w katalogu staging. Testy: `ScenarioE2ETests.S32_UpdateScript_CopiesTheNewRelease_AndLeavesProtectedFilesLogsAndLocksUntouched` (skrypt i `robocopy` naprawdę, paczka z `logs` i `locks`), `UpdateProtectionTests.Script_ExcludesLogsAndLocksOfThePackage` — PASS.

## Do sprawdzenia ręcznie

- S33: w GitHub Actions, czy CI ruszył po pushu `feat/sc-1-...` i przeszedł. `ci.yml` wyzwala się na push `develop` i `feat/**` oraz na pull requesty, robi restore, build i testy na `windows-latest`, bez publikacji.
- S15/S29: brak uprawnień do usługi sprawdzony tylko na atrapie; prawdziwe usługi i konto bez podniesienia obejmuje tabela odbioru.
- S30: wg raportu W3 nie zrzucono trybu Dockera `auto` ani otwartej listy trybów; kolumna Source w Services przy oknie minimalnym nadal ucięta; blokada aktualizacji sprawdzona headless.

## Sprawdzenia

- `dotnet build ServicesChecker.sln`: 0 błędów, 26 ostrzeżeń.
- `dotnet test ServicesChecker.sln`: Domain 73/73; Infrastructure 458 zaliczonych, 27 pominiętych (485); UI 402 zaliczone, 3 pominięte (405); Mcp 136/136; 0 niepowodzeń.
- Nowe testy: 22 (Mcp 11, Infrastructure 4, UI 7). Przechodzą na istniejącym kodzie od pierwszej poprawnej wersji, więc nie widziano ich czerwonych z powodu błędu produktu (poza wariantem S32 wyżej).
- Po fali poprawek W3 (`dotnet test ServicesChecker.sln`): Domain 73/73; Infrastructure 469 zaliczonych, 27 pominiętych (496); UI 407 zaliczonych, 3 pominięte (410); Mcp 144/144; 0 niepowodzeń.
