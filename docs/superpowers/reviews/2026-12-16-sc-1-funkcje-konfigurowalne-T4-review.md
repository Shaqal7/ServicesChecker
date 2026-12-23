VERDICT: APPROVE WITH CHANGES
FINDINGS: B=0 I=1 M=5
REPORT: docs/superpowers/reviews/2026-12-16-sc-1-funkcje-konfigurowalne-T4-review.md

# SC-1 T4 — review taska (size L, reviewer zamiast Codexa)

- **Zakres:** `0013172..be1314d` (commit `be1314d feat: deploy, roll back and update packages (SC-1 T4)`), 24 pliki, +3763 / -3.
- **Kontrakt:** plan § T4 + Review Focus 1; spec §4.3 (`deployments[]`), §4.6, §5.3, §5.4, §5.5, §5.6, §5.7, §7, AC3–AC5.
- **Codex:** not run (brak codex CLI na tym komputerze); ten raport jest ścieżką zastępczą.
- **Worktree review:** `worktrees\review-sc-1-T4` (detached `be1314d`). Sondy wstawione tymczasowo do `DeploymentServiceTests.cs`, mutanty w `DeploymentService.cs` i `DeploymentBackups.cs`; wszystko przywrócone `git checkout`, `git status --short` pusty, solucja przebudowana po przywróceniu. Treść sond: `sesje\2026-12-16\SC-1\scratch\W1\review-T4\probes.cs.txt`.

## Weryfikacja nagłówka implementera

| Twierdzenie | Wynik | Dowód |
|---|---|---|
| build bez błędów | potwierdzone | `DOTNET_CLI_UI_LANGUAGE=en dotnet test ServicesChecker.sln` buduje się; po przywróceniu mutantów `dotnet build` → `Build succeeded.` |
| Domain 73/73 | potwierdzone | `Passed! - Failed: 0, Passed: 73, Skipped: 0, Total: 73` |
| Infrastructure 371 + 27 / 398 | potwierdzone | `Passed! - Failed: 0, Passed: 371, Skipped: 27, Total: 398` |
| UI 205 + 3 / 208 | potwierdzone | `Passed! - Failed: 0, Passed: 205, Skipped: 3, Total: 208` |
| 71 testów T4, 3× bez flaków | potwierdzone | filtr `DeploymentServiceTests\|ProcessRunnerTests\|LineDiffTests\|WindowsServiceControlTests` 3× → `Passed: 74` (71 + 3 moje sondy obecne wtedy w binarce), 0 błędów |
| org-grep 0 | potwierdzone | `org-grep.sh <review worktree> 0013172..be1314d` → `org-grep matches: 0` |
| Odstępstwo 1 (pliki do usunięcia kopiowane w kroku 6, kasowane w 7) | akceptowalne | kopia jest kompletna przed pierwszym zapisem; `PrepareBackupAsync` → `CreateAsync(overwritten, removed)` |
| Odstępstwo 2 (przywrócenie pomija pliki równe kopii) | akceptowalne | `DeploymentBackups.cs:143`; mutanty pokazują, że S17/S36 to pokrywają |
| Odstępstwo 3 (krok 11 startuje wszystkie `stopServices`, ścieżki błędu tylko zatrzymane w przebiegu) | akceptowalne | spec §5.3 kr. 4 vs kr. 10; usługa celowo zatrzymana przed wdrożeniem zostanie uruchomiona w kroku 11 — warto opisać w README (T9) |
| Odstępstwo 4 (`CancellationToken` w Rollback/Update; `GetInfoAsync`) | akceptowalne | token nieprzekazywany po `StopServicesAsync` (`CancellationToken.None` w krokach 5–13) |
| Odstępstwo 5 (`stateUnreadable` blokuje wdrożenie i przywrócenie) | akceptowalne | bezpieczniejsze niż plan; uszkodzony stan nadal = pusty (S24) |
| Odstępstwo 6 (`excludeFiles`/`compareFiles` względem korzenia paczki: `app.config` = tylko korzeń) | akceptowalne | zgodne z niezmiennikiem planu; T9 musi to opisać, bo `excludeFiles: ["x.properties"]` nie chroni `sub\x.properties` |
| Odstępstwo 7 (błąd odczytu porównywanego → cofnięcie) | akceptowalne | zgodne z planem kr. 7 „także w kroku 8” |
| Odstępstwo 8 (`wholeFolder` bez ponownego użycia kopii) | akceptowalne z ryzykiem | bez tożsamości nie da się rozpoznać „tej samej paczki”; przy `keepBackups: 1` udane ponowienie po błędzie komendy usunie kopię sprzed pierwszej próby |
| Odstępstwo 9 (retencja nie usuwa niezarejestrowanych katalogów) | akceptowalne | sieroty po awarii w kroku 6 zostają na dysku (rośnie zajętość), ale nie tracimy drogi powrotu |
| Odstępstwa 10–12 | akceptowalne | `LineDiff` publiczny; S37 na prawdziwym zabiciu procesu (mocniejsze niż plan); `DeployedAt` po przywróceniu bez zmiany |

## Znaleziska

### I1 — IMPORTANT (luka speca, kod zgodny z literą planu): „już wdrożone” po nieudanej komendzie i powrocie źródła do poprzedniej paczki
- **Miejsce:** `src/ServicesChecker.Infrastructure/Operations/DeploymentService.cs:267` (`SameIdentity(identity, state?.DeployedIdentity)`), także `GetInfoAsync` `:100` (`newer`).
- **Scenariusz:** v1 wdrożona z sukcesem → pobrana v2, wdrożenie v2 pada w `postDeploy` (usługi zatrzymane, w instalacji pliki v2, `InstalledSucceeded = false`, `DeployedIdentity` = v1) → zespół wycofuje zepsuty build z udziału, „Aktualizuj”/pobranie zwraca v1 → wdrożenie kończy się `NoChange` („już wdrożone”), usługi nietknięte, czyli **zostają zatrzymane**, w instalacji nadal pliki nieudanej v2; `GetInfoAsync` raportuje „brak nowszej”. Operator (albo agent przez MCP) widzi „brak zmian” przy niedziałającej aplikacji. Wyjście istnieje (`force` albo „Przywróć”), ale raport temu przeczy.
- **Dowód (sonda `PROBE_RevertedSourceAfterFailedCommand_...`, przeszła):** po sekwencji v1 OK → v2 `exit 1` → usunięcie folderu v2 z udziału → pobranie → wdrożenie: `report.Status == NoChange`, `Install()["app.dll"] == "v2"`, `_services.Calls` puste, `Svc A` = `Stopped`, `InstalledSucceeded == false`. `Passed! - Failed: 0, Passed: 3` (trzy sondy).
- **Uwaga:** spec §5.3 kr. 2 i plan kr. 3 każą porównywać wyłącznie z „ostatnio udanie wdrożoną”, więc to nie odstępstwo implementera, tylko przypadek nieopisany w specu (stan instalacji ≠ ostatnio udanie wdrożona). Decyzja dla prowadzącego/planisty.

### M1 — MINOR (H3): nazwa katalogu kopii ze stanu bez kontroli zawierania przy odczycie i przywróceniu
- **Miejsce:** `src/ServicesChecker.Infrastructure/Operations/DeploymentBackups.cs:58` (`PathOf`), użycia: `Read` `:109`, `HasFile` `:126`, `Restore` `:136`; wołane z `DeploymentService.cs:208, 581, 694` z `record.Directory` wczytanym z `deploy-state.json`.
- **Scenariusz:** ręcznie zmieniony / uszkodzony wpis `backups[].directory` (np. `..\..\evil`) sprawia, że „Przywróć” czyta `backup.json` i kopiuje pliki z dowolnego katalogu poza `_backups` do `installDir`. **Kasowanie poza `_backups` nie jest możliwe:** `Remove` (`:182-193`) wymaga nazwy w formacie znacznika czasu i katalogu bezpośrednio w `Root`, a `TryDelete` w `CreateAsync` dostaje tylko nazwę wygenerowaną przez `NewName`. Zapis trafia wyłącznie pod `installDir` (`DeploymentFiles.Under`). Niespójne z `SafeManifest` (`DeploymentService.cs:462`), który wpisy manifestu z tego samego pliku stanu filtruje.
- **Dowód (sonda `PROBE_H3_...`, przeszła):** po udanym wdrożeniu `x.txt` i podmianie `Directory` na ścieżkę względną `..\..\..\evil` przywrócenie zapisało w instalacji `x.txt == "EVIL"` (z katalogu spoza `_backups`); katalog `evil` i prawdziwa kopia nietknięte; ostrzeżenie `backupNotRemoved`.
- **Waga:** wymaga zapisu do lokalnego pliku stanu (nie do profilu zespołu); obrona w głąb, nie luka wprost.

### M2 — MINOR (H4): zabicie „po nazwie” zabija też procesy potomne o innych nazwach
- **Miejsce:** `src/ServicesChecker.Infrastructure/Services/ProcessRunner.cs:42` (`process.Kill(entireProcessTree: true)`).
- **Scenariusz:** niezmiennik planu „kill tylko procesów z `killOnStopTimeout`” jest spełniony dla dopasowania nazw (`GetProcessesByName`, z `.exe` i bez, pomija własny PID `:38`), ale całe drzewo dopasowanego procesu ginie, łącznie z potomkami o nazwach spoza listy.
- **Dowód (sonda `PROBE_H4_...`, przeszła):** kopia `cmd.exe` pod unikalną nazwą uruchamia `ServicesChecker.TestHelper.exe wait`; `KillByNameAsync(<unikalna nazwa>)` → `1`, a dziecko `ServicesChecker.TestHelper` kończy się w ≤ 5 s.
- **Własny proces:** pominięcie po PID potwierdzone w kodzie. Przypadek, w którym ServicesChecker jest potomkiem procesu z listy: z pamięci .NET `Process.Kill(true)` rzuca `InvalidOperationException`, gdy drzewo zawiera proces wołający (łapane w `:46`) — **HYPOTHESIS, niesprawdzone**.

### M3 — MINOR (HYPOTHESIS): `AggregateException` z `Kill(entireProcessTree: true)` nieobsłużony; po zatrzymaniu usług nieoczekiwany wyjątek zostawia je zatrzymane
- **Miejsce:** `ProcessRunner.cs:46` i `:150` łapią `Win32Exception`, `InvalidOperationException`, `NotSupportedException` (`TimeoutException`), a `Process.Kill(true)` zgłasza `AggregateException`, gdy części drzewa nie da się zakończyć. Wyjątek wychodzi przez `StopServicesAsync` (`DeploymentService.cs:489`) do `RunAsync` `:124` → `unexpectedError`.
- **Skutek:** w kroku 5 usługi zatrzymane wcześniej w tym przebiegu **nie są uruchamiane z powrotem** (spec §5.3 kr. 4 wymaga ich startu). Ogólniej: każdy wyjątek spoza obsłużonych typów po `StopServicesAsync` kończy operację bez startu usług i (po rejestracji kopii) z kopią `oczekującą`.
- **Dowód:** tylko analiza kodu; nie sprowokowałem procesu, którego potomka nie da się zabić (wymaga innego konta / podniesienia). Prawdopodobieństwo niskie.

### M4 — MINOR (H2): diff plików porównywanych bez limitu długości linii i dla plików binarnych; trafia w całości do dziennika
- **Miejsce:** `DeploymentService.cs:674` (`File.ReadAllLines` obu plików + `LineDiff.Compute`), `DeploymentOptions.MaxDiffLines = 100` (limit liczby linii, nie ich długości); `FileOperationLog.cs:60` serializuje cały raport (`FileDifferences`, `CommandOutput`).
- **Ocena wobec speca:** obecność diffu w raporcie i raportu w dzienniku jest wymagana (spec §5.3 kr. 7 „diff liniowy, przycięty”, §5.7), więc sekrety z plików konfiguracyjnych w dzienniku i w odpowiedzi MCP to cecha projektu, nie błąd T4 — README (T9) powinno o tym ostrzec. Ponad spec: jedna długa linia (zminifikowany JSON, plik binarny z `compareFiles: ["*.dll"]`) przechodzi w całości, więc „przycięty” nie ogranicza rozmiaru wpisu. Dowód: analiza kodu.

### M5 — MINOR: brak testu przywrócenia do kopii, której przebieg się nie udał (z niepustą tożsamością)
- **Miejsce:** `DeploymentService.cs:792` (`if (backup.PreviousSucceeded)`), spec §5.4 „udanie wdrożona = ta sama tylko, gdy jej przebieg się udał, inaczej brak”.
- **Dowód:** mutant `if (backup.PreviousSucceeded)` → `if (true)` przeżywa: `DeploymentServiceTests` → `Passed! - Failed: 0, Passed: 53, Total: 53`. Jedyny test z `PreviousSucceeded = false` (S39) ma `PreviousIdentity = null`, więc mutant tam nie zmienia wyniku. Kod jest dziś poprawny; zepsucie tej gałęzi sprawiłoby, że po przywróceniu nieudanej wersji jej ponowne wdrożenie byłoby pomijane jako „już wdrożone”.
- Dodatkowo (bez mutanta): S25 nie ustawia `verifyEndpoints`, więc „przywrócenie sprawdza endpointy” jest pokryte tylko kodem (`:234`), nie testem.

## Review Focus 1 — ścieżki błędu spec §5.3 → stan AC3

| Ścieżka | Stan końcowy w kodzie | Dowód |
|---|---|---|
| walidacja (`installDir`, „najpierw pobierz”, usługi, komenda, kopia `oczekująca`, stan nieczytelny) | `Failed`, nic nie zmienione, usługi nietknięte | `:242-261`; testy S15 ×2, S21, `PostDeployCommandMissing`, `InstallDirMissing`; mutant na `:255` zabity (S36, S37) |
| ta sama tożsamość | `NoChange`, bez usług | `:267`; S20; zob. I1 |
| pusta lista plików | `Failed` przed usługami | `:288`; S35 |
| anulowanie | tylko do `:297`; później `CancellationToken.None` | `Deploy_CancelledBeforeServicesStop_ChangesNothing` |
| usługa nie staje / brak uprawnień przy zatrzymaniu | start zatrzymanych w przebiegu (odwrotnie), pliki nietknięte, brak kopii | `:496-500`; S16 ×3, `AccessDeniedWhenStopping`; mutant usuwający start zabity (3 testy); wyjątek: M3 |
| błąd kopii zapasowej / rejestracji w stanie | częściowa kopia usunięta, start usług, `Failed` | `:596-628`, `:311-315`; S36 |
| błąd kopii plików / porównania | przywrócenie → stan z rekordu → kopia usunięta → start → `RolledBack` | `:321-335`; S17 |
| nieudane cofnięcie | `Failed` + lista, usługi zatrzymane, kopia `oczekująca`, kolejne wdrożenie odmawia | `:324-329`; S36 |
| zapis stanu w kroku 9 nieudany | `Warning`, kopia zostaje `oczekująca` | `:338`, `FinishSave`; analiza kodu (bez testu) |
| `postDeploy` błąd / limit czasu / nie startuje | `Failed`, usługi zatrzymane, wyjście w raporcie, tożsamość niezapisana, kopia `pełna` | `:341`, `:830-851`; S18 ×2, drzewo, stdin |
| ponowienie tej samej paczki | ta sama kopia znów `oczekująca` | `:579-587`; S38; mutant zabity |
| usługa nie wstaje / endpoint | `Warning`, tożsamość zapisana | `:345-347`; S22 ×2 |
| proces zabity w trakcie kopii | kopia `oczekująca` → odmowa → przywrócenie odtwarza | S37 (prawdziwy proces) |

Kolejność z Review Focus: walidacja przed zatrzymaniem usług — tak; kopia przed pierwszym zapisem — tak (`PrepareBackupAsync` przed `CopyAndCompare`); manifest po kopii — tak (`SaveInstalledAsync` po `CopyAndCompare`); tożsamość jako wdrożona po kroku 10–12 — tak (`SaveDeployedAsync`, także przy ostrzeżeniach, zgodnie ze spec kr. 12); usługi zatrzymane tylko po nieudanej komendzie (i nieudanym cofnięciu, zgodnie ze spec kr. 6) — tak.

## Pokrycie niezmienników i pułapek planu T4

| Niezmiennik / pułapka | Status | Jak / gdzie |
|---|---|---|
| pliki spoza manifestu i paczki nietknięte; pusty manifest = brak sprzątania | sprawdzone | kod `:305-309`, `SafeManifest`; S23, S24 (`CorruptedState_DoesNotCleanUpByManifest`); mutant `:307` zabity (S35) |
| `excludeDirs: ["*"]` = tylko korzeń; wzorce względne, bez wielkości liter | sprawdzone | `DeploymentFiles.cs:51-85`; testy `ExcludeDirsStar`, `ExcludeDirsPattern`, S35 (inna wielkość liter) |
| kopia w `_backups\<segment>\<czas>`, segment z kontrolą zawierania, nazwy sortowalne | sprawdzone | `DeploymentBackups.For` `:32-53` (segment = nazwa pliku blokady, kontrola rodzica, junction); test `..`; mutant retencji zabity; odczyt nazw ze stanu: M1 |
| przywrócenie = odwrotność 6–8, także z `oczekującej`; stan z kopii; zużyta usunięta; brak kopii → `Failed`; stop/start/endpointy | sprawdzone (endpointy tylko kod) | `:179-235`, `:782-812`; S25 ×2, S37, S38, S39; mutant `Added` zabity; luka testu: M5 |
| „Aktualizuj” zajmuje obie blokady raz, pobranie pod trzymaną blokadą | sprawdzone | `:149-177` (`FetchUnderLockAsync(..., held, ...)`); test `Update_NewPackage_HoldsItsOwnLocks...` (drugi proces dostaje `BUSY`) |
| proces potomny: stdin zamknięty, stdout/stderr przekierowane | sprawdzone | `ProcessRunner.cs:76-111`; testy stdin w `ProcessRunnerTests` i `Deploy_PostDeployCommandReadingStdin_DoesNotHang` |
| brak uprawnień = kod „wymagane uprawnienia administratora”, nie wyjątek | sprawdzone (bez prawdziwej odmowy SCM poza `EventLog`) | `WindowsServiceManager` `FromWin32Error`, `Control` łapie `InvalidOperationException` z `Win32Exception`; `WindowsServiceControlTests`; S15 |
| kill tylko z `killOnStopTimeout`, `.exe` i bez | sprawdzone z zastrzeżeniem | `ProcessRunner.cs:23-60`; S16; drzewo procesu: M2 |
| wyjście komendy ograniczone, dekodowanie tolerancyjne | sprawdzone | `LastLines(200)`, UTF-8 bez wyjątków; `ProcessRunnerTests` (ostatnie N linii) |
| anulowanie po zatrzymaniu nie przerywa 6–13 | sprawdzone | kod: wszystkie wywołania po `:300` z `CancellationToken.None` |
| testy bez uprawnień administratora | sprawdzone | testy przeszły w zwykłej sesji; usługi przez `FakeServiceManager` |
| nic na stdout (tryb `--mcp`) | sprawdzone | w `src` diffu brak `Console.*`; `Trace.WriteLine` bez `ConsoleTraceListener` w repo (grep) |
| brak danych organizacji | sprawdzone | `org-grep matches: 0` |

## Pokrycie testów wymienionych w planie

| Test z planu | Status | Test |
|---|---|---|
| S14–S26, S35–S39 (nazwa i wynik) | obecne, przechodzą | 52 testy `DeploymentServiceTests`, nazwy z prefiksem scenariusza |
| S37 jednostkowo (stan przygotowany ręcznie) | zastąpione mocniejszym | prawdziwy proces `deploy-freeze` zabity w trakcie |
| kolejność zatrzymania i odwrotna startu | obecny | `Deploy_SeveralServices_StopsThemInOrder...` |
| ponowne wdrożenie po błędzie `postDeploy` bez `force` | obecny | `Deploy_AfterFailedPostDeploy_IsNotSkippedWithoutForce` |
| `postDeploy` po limicie zabity z drzewem | obecny | `Deploy_PostDeployTimeout_KillsTheWholeProcessTree` |
| `wholeFolder` nigdy `NoChange` | obecny | `Deploy_WholeFolderSource_IsNeverNoChange` |
| `oczekująca` po nieudanym cofnięciu nietknięta przez retencję | obecny (rekord przygotowany ręcznie) | `Deploy_PendingBackupOlderThanTheLatest_IsKeptByRetention`; mutant retencji zabity |
| „Aktualizuj” bez „operacja w toku” od siebie, drugi proces tak | obecny | `Update_NewPackage_HoldsItsOwnLocks...` |
| równoległe wdrożenie → „operacja w toku” | obecny | `Deploy_SameDeploymentInParallel_...` |
| nazwa `..` nic poza `_backups` | obecny | `Deploy_DeploymentNamedDotDot_...` |
| `postDeploy` czytający stdin nie wisi | obecny | `Deploy_PostDeployCommandReadingStdin_DoesNotHang` |

Mutanty (7, w dwóch partiach + 1 osobno): Pending w walidacji, start usług po błędzie zatrzymania, ponowne użycie kopii, filtr wykluczeń przy usuwaniu, retencja, usuwanie `Added` przy przywróceniu — zabite (łącznie 6 + 8 testów czerwonych); `PreviousSucceeded` — przeżył (M5). Bezzębnych asercji w przejrzanych testach (S14, S16, S25, retencja `Pending`, `..`) nie znalazłem.

## Hipotezy ze skanu bezpieczeństwa — werdykty

- **H1 (`postDeploy`, `killOnStopTimeout`, `installDir` z profilu):** zgodne ze spec §4.3, §5.3, §7 (profil zaufany jak skrypt). `installDir` musi być absolutny i istnieć (`DeploymentService.cs:436`), `postDeploy.command` absolutny i istniejący (`:252`), katalog roboczy = `installDir`, argumenty dowolne (spec). Nazwy do zabicia wyłącznie z konfiguracji, własny PID pominięty. Jedyne poszerzenie: zabijanie drzewa (M2). `installDir` może wskazywać dowolny istniejący katalog (np. systemowy) — spec na to pozwala, sprzątanie i tak ograniczone do manifestu.
- **H2 (diff w raporcie i dzienniku):** wymagane przez spec; ponad spec tylko brak limitu długości linii / binaria (M4).
- **H3 (`PathOf` z nazwą ze stanu):** potwierdzone dla odczytu i kopiowania do instalacji, obalone dla kasowania poza `_backups` (M1).
- **H4 (kill po nazwie):** nigdy własny PID; tylko nazwy z listy, ale z całym drzewem (M2); ryzyko procesów systemowych zależy wyłącznie od wpisu w profilu — spec tego nie ogranicza.

## Czego nie sprawdziłem

- Prawdziwych usług Windows (start/stop/odmowa SCM z uprawnieniami) — tylko atrapa i `WindowsServiceControlTests`; należy do odbioru Tomka.
- M3 bez sondy (brak procesu niemożliwego do zabicia bez podniesienia uprawnień).
- Nakładania się `installDir` z `packagesRoot` / `_backups` (spec mówi „kopia nigdy w `installDir`”, walidacji nakładania nie ma) — nie badane.
- Zachowania `--mcp` (T5) z raportami T4 — poza zakresem.

## Ledger

Poprawki: `e75d539 fix: harden deployment after the T4 review (SC-1 T4 I1, M1-M5)`. Każdy test regresji uruchomiony czerwono na kodzie sprzed poprawki (M5: na dwóch tymczasowych mutantach, kod był poprawny), potem zielono. Całość: Domain 73/73, Infrastructure 391 + 27 pominiętych / 418, UI 242 + 3 / 245.

| ID | Werdykt | Dowód | Commit |
|---|---|---|---|
| I1 | CONFIRMED | `DeploymentService.cs:267` porównywał tylko z `DeployedIdentity`; test `Deploy_SourceBackToTheDeployedPackageAfterAFailedCommand_DeploysItAgainInsteadOfNoChange` czerwony: najpierw `NewerFetched` = `False` (oczekiwane `True`), po poprawce `GetInfoAsync` — `NoChange` zamiast `Success`. Poprawka: „już wdrożone” = tożsamość równa ostatnio udanie wdrożonej **i** instalacji, której przebieg się udał (`IsDeployed`); `NewerFetched` = negacja tej samej reguły | `e75d539` |
| M1 | CONFIRMED | `DeploymentBackups.PathOf` bez kontroli dla nazw ze stanu; test `Rollback_BackupDirectoryInStatePointsOutsideTheBackups_FailsWithoutChanges` czerwony (`Success` zamiast `Failed`). Poprawka: `Read`, `HasFile`, `Restore`, `Remove` przyjmują tylko nazwy w formacie znacznika czasu (`Resolve`); niepoprawna nazwa → `backupUnreadable`, nic nie zmienione | `e75d539` |
| M2 | CONFIRMED | `ProcessRunner.cs:42` `Kill(entireProcessTree: true)`; test `KillByNameAsync_ProcessWithAChildOfAnotherName_KillsOnlyTheNamedProcess` czerwony (dziecko o innej nazwie zabite). Poprawka: `process.Kill()` tylko dopasowanego procesu; `spawn-child` helpera startuje oryginalny exe (dziecko ma inną nazwę niż przemianowany rodzic) | `e75d539` |
| M3 | CONFIRMED (częściowo sonda, częściowo kod) | `AggregateException` z `Kill(true)` niesprowokowany prawdziwym procesem (wymaga drzewa, którego nie da się zakończyć). Ścieżka „wyjątek po zatrzymaniu usług zostawia je zatrzymane” potwierdzona testami: `Deploy_UnexpectedErrorWhileStoppingAService_...` i `Deploy_KillAfterStopTimeoutThrows_...` (atrapa rzuca `AggregateException`) czerwone — `Svc A` zostawała zatrzymana, wynik `unexpectedError`; `Deploy_UnexpectedErrorWhileStartingAService_...` czerwony (`Failed`, reszta usług niewystartowana, tożsamość niezapisana). Poprawka: wyjątek przy zatrzymaniu = błąd `serviceControlFailed` + start zatrzymanych w przebiegu; wyjątek przy starcie = ostrzeżenie `serviceNotStarted`, start pozostałych; `ProcessRunner.Kill` (limit `postDeploy`) łapie też `AggregateException` (bez testu: nie da się go wywołać bez podniesienia uprawnień); po M2 `KillByNameAsync` nie zabija drzewa, więc tam `AggregateException` nie występuje | `e75d539` |
| M4 | CONFIRMED (część kodu; README → T9) | `DeploymentService.cs:674` bez limitu długości linii i dla binariów; testy `Deploy_ComparedFileWithAVeryLongLine_...` (linia 20 000 znaków w raporcie) i `Deploy_ComparedBinaryFileDiffers_...` (diff liniowy z binarium) czerwone. Poprawka: `LineDiff.Compute(..., maxLineLength)` tnie linie `-`/`+` do `DeploymentOptions.MaxDiffLineLength` (500) z `...` i `Truncated`; plik z bajtem NUL w pierwszych 8000 bajtach → `FileDifference.Binary = true` bez linii; test `LineDiffTests.Compute_LineLongerThanTheLineLimit_IsCutAndMarkedTruncated` | `e75d539` |
| M5 | CONFIRMED (luka testu, kod poprawny) | Nowy test `Rollback_ToAVersionWhoseRunFailed_LeavesNoDeployedVersionAndChecksTheEndpoints` zielony na kodzie; czerwony na mutancie `if (backup.PreviousSucceeded)` → `if (true)` (`DeployedIdentity` = tożsamość build-2) i na mutancie bez `VerifyEndpointsAsync` w przywróceniu (Moq `Verify` nie spełniony); mutanty cofnięte | `e75d539` |
