VERDICT: APPROVE WITH CHANGES
FINDINGS: B=0 I=0 M=4
REPORT: docs/superpowers/reviews/2026-12-16-sc-1-funkcje-konfigurowalne-T2-review.md

# SC-1 T2 — review taska (size L, reviewer zamiast Codexa)

- **Zakres:** `99ef434..be5de8d` (commit `be5de8d feat: add operation locks, shared deploy state and operation log (SC-1 T2)`), 34 pliki, +1916.
- **Kontrakt:** plan `docs/superpowers/plans/2026-12-16-sc-1-funkcje-konfigurowalne.md` § T2 + Review Focus 2; spec §4.6, §5.6, §5.7.
- **Codex:** not run (brak codex CLI na tym komputerze); ten raport jest ścieżką zastępczą.
- **Worktree review:** `E:\PROJECTS\.net\ServicesChecker-avalonia\worktrees\review-sc-1-T2` (detached `be5de8d`); po mutantach i sondzie `git status --short` pusty.

## Weryfikacja nagłówka implementera

| Twierdzenie | Wynik | Dowód |
|---|---|---|
| build 0 błędów | potwierdzone | `DOTNET_CLI_UI_LANGUAGE=en dotnet test ServicesChecker.sln` — build przeszedł (tylko ostrzeżenia NU1507/NU1903/CA1416/CS8619 sprzed taska) |
| Domain 73/73 | potwierdzone | `Passed! - Failed: 0, Passed: 73, Skipped: 0, Total: 73` |
| Infrastructure 226 + 27 skipped / 253 | potwierdzone | `Passed! - Failed: 0, Passed: 226, Skipped: 27, Total: 253` |
| UI 203 + 3 skipped / 206 | potwierdzone | `Passed! - Failed: 0, Passed: 203, Skipped: 3, Total: 206` |
| Odstępstwo 1: dziennik z `FileShare.Read` zamiast `ReadWrite`, bo przy `ReadWrite` dwa procesy nadpisują wpisy | **potwierdzone, odstępstwo uzasadnione** | mutant `FileShare.ReadWrite` w `FileOperationLog.cs:78` → `AppendAsync_TwoProcessesAppendingAtOnce_KeepEveryEntry` czerwony 2/2 przebiegi (`Failed: 1, Passed: 9`). Konsekwencja: M3 niżej |
| Odstępstwo 2: `AppendAsync` bez `CancellationToken` | akceptowalne | uzasadnione w dokumentacji interfejsu (`IOperationLog.cs`: anulowana operacja też ma trafić do dziennika) |
| Odstępstwo 3: istniejący, nieczytelny `deploy-state.json` → `stateUnreadable`, update odmawia zapisu | **działa, ale bez testu** | sonda B: `Saved = False, Error = stateNotSaved, Warnings = stateUnreadable`, plik nienadpisany; mutant usuwający strażnika przechodzi wszystkie testy (M2) |

## Znaleziska

### M1 — MINOR: test „zapis przy równoległym czytelniku z drugiego procesu” nie może wykryć czytelnika poza blokadą stanu
- **Miejsce:** `tests/ServicesChecker.Infrastructure.Tests/Operations/JsonDeployStateStoreTests.cs:229` (`UpdateAsync_WhileAnotherProcessKeepsReading_Succeeds`) wobec niezmiennika z planu „każdy czytelnik przez magazyn stanu; odczyt i zapis pod krótką blokadą pliku stanu (podmiana pada przy otwartym czytelniku, P1-08)”.
- **Scenariusz:** ktoś zmienia `ReadAsync` tak, że czyta bez blokady pliku stanu (albo kolejny task dodaje czytelnika omijającego magazyn). Test nadal jest zielony, bo ponowienia `File.Move` w `AtomicFileWriter` (5 × 50 ms) maskują kolizję w tym obciążeniu; niezmiennik P1-08 nie jest chroniony testem.
- **Dowód:** mutant w worktree review — `ReadAsync` bez `EnterAsync` (guard = `MemoryStream`), helper przebudowany z mutantem; `dotnet test --filter UpdateAsync_WhileAnotherProcessKeepsReading` 3 razy: `Passed! - Failed: 0, Passed: 1` ×3. Mutant cofnięty (`git checkout`).
- Dla porównania: mutant, w którym blokada pliku stanu nie wyklucza (`FileShare.ReadWrite`), jest wykrywany — czerwone `UpdateAsync_ParallelFromTwoProcesses_LosesNoChange` i `UpdateAsync_ParallelInOneProcess_LosesNoChange`. Odczyt-modyfikacja-zapis jest więc chroniony testem; niechroniony jest tylko czytelnik.

### M2 — MINOR: gałąź „istniejący plik nieczytelny → odmowa zapisu” (odstępstwo 3) nie ma testu
- **Miejsce:** `src/ServicesChecker.Infrastructure/Operations/JsonDeployStateStore.cs:61-67`.
- **Scenariusz:** regresja usuwająca tego strażnika sprawia, że update po nieudanym odczycie (plik trzymany przez inny program, brak uprawnień do odczytu) liczy nowy stan od pustego i może zastąpić `deploy-state.json` stanem bez wdrożeń i kopii zapasowych (utrata rekordów kopii → brak „Przywróć”). Żaden test tego nie wykrywa.
- **Dowód:** mutant `if (unreadable is not null && false)` → `dotnet test --filter FullyQualifiedName~Operations`: `Passed! - Failed: 0, Passed: 44`. Obecne zachowanie jest poprawne (sonda B: plik trzymany z `FileShare.None` → `Saved=False`, `stateNotSaved`, ostrzeżenie `stateUnreadable`, po zwolnieniu stan nadal zawiera tylko `A`). Sonda usunięta.

### M3 — MINOR: skutek odstępstwa 1 — czytelnik dziennika z `FileShare.Read` po cichu gubi wpis
- **Miejsce:** `src/ServicesChecker.Infrastructure/Operations/FileOperationLog.cs:78` (`FileShare.Read`) i `:82` (40 prób), kontrakt `IOperationLog`.
- **Scenariusz:** dowolny czytelnik otwierający dziennik z `FileShare.Read` — a tak otwierają domyślnie `File.ReadAllText`, `File.ReadAllLines`, `new StreamReader(path)` — blokuje zapisującego. Gdy trzyma plik dłużej niż ok. 0,9 s (np. przyszły podgląd dziennika w GUI albo narzędzie MCP czytające dziennik strumieniowo, edytor trzymający plik), `AppendAsync` czeka ~0,9 s, a potem wpis przepada (tylko stderr/Trace). Interfejs `IOperationLog` tego wymagania wobec czytelników nie wyraża; jedyny test czytelnika (`FileOperationLogTests.cs:148`) używa przyjaznego `FileShare.ReadWrite`.
- **Dowód (sonda A, usunięta):** czytelnik `new FileStream(path, Open, Read, FileShare.Read)` trzymany podczas `AppendAsync` → stderr `ServicesChecker: operation log not written: IOException: The process cannot access the file ... because it is being used by another process.`, `PROBE-A elapsed 881 ms`, w pliku 1 wpis zamiast 2.
- Samo odstępstwo jest słuszne (mutant potwierdził utratę wpisów przy `ReadWrite`); znalezisko dotyczy niewyrażonego wymagania dla przyszłych czytelników (T5/T6).

### M4 — MINOR (HYPOTHESIS, nie uruchamiane): test dwóch procesów dziennika jest wrażliwy na północ
- **Miejsce:** `tests/ServicesChecker.Infrastructure.Tests/Operations/FileOperationLogTests.cs:184`.
- **Scenariusz:** helpery logują zegarem systemowym, a test wylicza nazwę pliku z `DateTimeOffset.Now` dopiero po `DONE`. Przebieg przechodzący przez północ rozdziela wpisy na dwa pliki albo czyta plik z nowego dnia → `HaveCount(600)` czerwony. Rzadki flake w CI. Wniosek z odczytu kodu, nie odtworzony.

## Tabela pokrycia (plan § T2 i Review Focus 2)

### Interfejsy

| Punkt | Status | Jak / gdzie |
|---|---|---|
| Blokada: zakres `source:`/`deployment:`, uchwyt albo „zajęte”, nigdy nie czeka | sprawdzone | odczyt `FileOperationLock.cs:26-79` (brak pętli, brak oczekiwania); testy `FileOperationLockTests` zielone |
| Uchwyt przekazywalny operacji pod tą samą blokadą | sprawdzone | `IOperationLockHandle.Holds/Scopes/IsReleased`; test `TryAcquire_SeveralScopes_HandleHoldsAllAndReleasesAll` |
| Wiele zakresów: wszystkie albo żaden | sprawdzone | `FileOperationLock.cs:58-62` zwalnia zajęte; test `TryAcquire_SeveralScopes_OneBusy_TakesNoneAndNamesTheBusyItem` |
| Magazyn stanu: update `stan → nowy stan` atomowo między procesami | sprawdzone | mutant (blokada niewyłączna) wykryty przez 2 testy; test dwóch procesów + bieżący proces, 120 wpisów |
| Uszkodzony / brakujący plik → stan pusty + ostrzeżenie | sprawdzone | `LoadAsync` `:93-105`; testy `ReadAsync_MissingFile…`, `ReadAsync_CorruptedFile…`, `ReadAsync_JsonNull_IsCorrupted` |
| Nieudany zapis → `stateNotSaved`, nie wyjątek | sprawdzone | `:77-80`; test `UpdateAsync_StateCannotBeWritten…` (plik ReadOnly) i `…LockHeldLongerThanTheTimeout…` |
| Raport: statusy, kroki, różnice, wyjście komendy, błędy jako kody z argumentami | sprawdzone | `OperationReport.cs`, `OperationStatus`, `OperationMessage` (równość po argumentach); test serializacji w `AppendAsync_WritesTheReportToTodaysFileWithATimestamp` |
| Dziennik `logs\operations-<yyyyMMdd>.log`, retencja 14 dni przy pierwszym zapisie dnia | sprawdzone | `FileOperationLog.cs:45-57, 90-109`; testy retencji (granica −14 zostaje, −15 usuwany, obce nazwy nietknięte) |

### Niezmienniki i pułapki

| Punkt | Status | Jak / gdzie |
|---|---|---|
| Blokada = plik w `locks` z `FileShare.None`, zwalniana przy śmierci procesu | sprawdzone | `LockFile.cs:25`; test `TryAcquire_AfterHoldingProcessWasKilled_Succeeds` (helper zabity `Kill`) zielony |
| Zwalniana przy wyjątku i z dowolnego wątku; nie nazwany mutex; nierekurencyjna | sprawdzone | `Handle.Dispose` przez `Interlocked.Exchange` (idempotentne, bez powinowactwa); testy `Lock_ReleasedWhenOperationThrows`, `Lock_ReleasedOnAnotherThreadAfterAwait` (asercja różnych wątków), `TryAcquire_SameScopeTwiceInOneProcess…` |
| Nazwa pliku blokady bezpieczna (znaki, długość, skrót) i bez wielkości liter | sprawdzone | `FileNameFor` `:86-99` (część czytelna `[a-z0-9_-]` ≤ 32 + SHA-256 z `ToUpperInvariant`, 16 hex); testy `..`, znaki zabronione, `CON`, spacje, 400 znaków, różnica wielkości liter; `OperationScope` równość `OrdinalIgnoreCase` spójna z `Distinct()` |
| Kolizja nazw: plik blokady stanu vs pliki zakresów | sprawdzone | `deploy-state.lock` vs `source-…-<hash>.lock`/`deployment-…` — rozłączne wzorce (odczyt) |
| Odczyt i zapis stanu pod krótką blokadą pliku, jedyna czekająca, limit kilku sekund | sprawdzone | `EnterAsync` `:127-166` (bramka w procesie + plik, wspólny stoper, domyślnie 5 s, `DeployStateStoreOptions`); zwolnienie bramki na każdej ścieżce (timeout, anulowanie, wyjątek) — odczyt kodu; test timeoutu zielony |
| Każdy czytelnik przez magazyn; podmiana nie pada przy otwartym czytelniku | sprawdzone częściowo | implementacja poprawna (`ReadAsync` pod blokadą); test tego nie chroni — **M1** |
| Zapis do pliku tymczasowego i podmiana | sprawdzone | `AtomicFileWriter` (T1, poza zakresem) — `File.Move(overwrite)`, sprzątanie `.tmp`; test sprawdza brak `*.tmp` po nieudanym zapisie |
| Dwie równoległe aktualizacje różnych wpisów obie widoczne | sprawdzone | testy w jednym procesie (dwie instancje magazynu) i między procesami; mutant wykryty |
| Dziennik: dopisywanie z krótkim ponowieniem, `FileShare.ReadWrite` (plan) | sprawdzone, odstępstwo | `FileShare.Read` + 40 prób; odstępstwo potwierdzone mutantem jako konieczne; skutek **M3** |
| Błąd dziennika połykany, na stderr / Trace, nie zmienia raportu | sprawdzone | `AppendAsync` `catch (Exception)` `:59-62`; testy `AppendAsync_WriteFails…`, `…LogsDirectoryCannotBeCreated…`; sonda pokazała wpis na stderr |
| Nic nie pisze na stdout | sprawdzone | `git diff 99ef434..be5de8d -- src \| grep -nE "Console\.(Write\|Out)\|Trace\.(Write\|Listeners)\|Debug\.Write"` → brak; jedyne wyjście to `Console.Error` i `Trace.TraceWarning` (domyślny listener = OutputDebugString). `Console.WriteLine` tylko w `tests/ServicesChecker.TestHelper` (nie działa pod `--mcp`) |
| Testy międzyprocesowe przez proces pomocniczy, nie wątki | sprawdzone | `HelperProcess` uruchamia `ServicesChecker.TestHelper.exe` (skopiowany do `bin` testów — sprawdzone `ls`), fallback `dotnet <dll>`; CI `windows-latest` |

### Testy z listy planu

| Test z planu | Status | Gdzie |
|---|---|---|
| Druga próba tego samego zakresu w tym samym procesie → „zajęte” | jest, zielony | `TryAcquire_SameScopeTwiceInOneProcess_SecondIsOperationInProgress`, `…ThroughAnotherLockInstance…` |
| … w drugim procesie → „zajęte” | jest, zielony (oba kierunki) | `TryAcquire_ScopeHeldByAnotherProcess…`, `TryAcquire_ScopeHeldInThisProcess_IsBusyForAnotherProcess` |
| Różne zakresy nie kolidują | jest | `TryAcquire_DifferentScopes_DoNotCollide` |
| Zwolniona po wyjątku i po `await` na innym wątku | jest | `Lock_ReleasedWhenOperationThrows`, `Lock_ReleasedOnAnotherThreadAfterAwait` |
| Blokada zabitego procesu do zajęcia | jest | `TryAcquire_AfterHoldingProcessWasKilled_Succeeds` |
| Dwie równoległe aktualizacje stanu z dwóch procesów | jest, zdolny do porażki (mutant) | `UpdateAsync_ParallelFromTwoProcesses_LosesNoChange` |
| Zapis stanu przy równoległym czytelniku z drugiego procesu | jest, ale nie wykrywa czytelnika bez blokady | `UpdateAsync_WhileAnotherProcessKeepsReading_Succeeds` — **M1** |
| Dwa procesy dopisują do dziennika, oba wpisy w pliku | jest, zdolny do porażki (mutant) | `AppendAsync_TwoProcessesAppendingAtOnce_KeepEveryEntry` (300 + 300); ryzyko północy **M4** |
| Uszkodzony plik stanu → pusty + ostrzeżenie, następny zapis tworzy poprawny plik | jest | `UpdateAsync_AfterCorruptedFile_WritesValidStateAndReportsTheWarning` |
| Dziennik z datą, usuwa pliki starsze niż 14 dni | jest | `AppendAsync_WritesTheReportToTodaysFileWithATimestamp`, `…DeletesLogsOlderThan14Days`, `…RetentionRunsAgainOnTheFirstWriteOfTheNextDay` |
| Błąd zapisu dziennika nie zmienia wyniku operacji | jest | `AppendAsync_WriteFails_DoesNotThrowAndDoesNotChangeTheReport` |

### Review Focus 2

| Punkt | Status | Jak |
|---|---|---|
| Zakres blokad (źródło + wdrożenie) | sprawdzone | wielozakresowe `TryAcquire` z jednym porządkiem (Kind, nazwa upper) i „wszystko albo nic”; brak zakleszczeń, bo nic nie czeka |
| Odczyt-modyfikacja-zapis stanu pod blokadą pliku | sprawdzone | odczyt `UpdateAsync` `:49-84` + mutant wykryty |
| Zachowanie po zabitym procesie | sprawdzone | blokada operacji: test z `Kill`; blokada stanu: ten sam mechanizm `LockFile` (odczyt); zapis atomowy, więc brak połówkowego `deploy-state.json` |
| Blokada niezwolniona po wyjątku | sprawdzone | `using` w `UpdateAsync` + test `UpdateAsync_UpdateFunctionThrows_PropagatesAndReleasesTheStateLock`; ścieżki `catch` w `TryAcquire` zwalniają zajęte strumienie |

### Pozostałe punkty briefu

| Punkt | Status | Jak |
|---|---|---|
| Dane organizacji w diffie | sprawdzone, brak | `git diff 99ef434..be5de8d \| grep -inE "<lista zakazanych nazw z CLAUDE.md projektu, poza repo>\|<IPv4>\|\\\\\\\\<host>"` → brak trafień; komunikat commita czysty. (Ostrzeżenie NU1507 wymienia źródło NuGet z nazwą firmy, ale pochodzi z konfiguracji użytkownika poza repo — `git ls-files \| grep -i nuget` pusty.) |
| Stdout pod `--mcp` | sprawdzone, czysto | jak wyżej |
| Testy bez zębów | sprawdzone | mutanty: blokada stanu (wykryta), `FileShare.ReadWrite` dziennika (wykryta), strażnik nieczytelnego pliku (**niewykryty → M2**), czytelnik bez blokady (**niewykryty → M1**) |
| Rejestracja DI | sprawdzone | singletony `IOperationLock`, `IDeployStateStore`, `IOperationLog`, `TryAddSingleton(TimeProvider.System)`; test rejestracji w zakresie diffu |
| Katalog `locks` a autoaktualizacja (T8) | sprawdzone, bez ryzyka teraz | skrypt używa `robocopy … /E /XF …` bez `/MIR`/`/PURGE` (`GitHubUpdateService.cs:179`), więc `locks` spoza paczki nie jest kasowany |

## Nie sprawdzone

- Fałszywe „operacja w toku” wywołane przez obcy uchwyt na pliku blokady (skaner antywirusowy, indeksowanie) zaraz po zwolnieniu — hipoteza bez dowodu, nie zgłaszam jako znaleziska.
- Głodzenie drugiego procesu przy długiej serii aktualizacji stanu z jednego procesu (odpytywanie co 20 ms, limit 5 s) — nie mierzone; w realnym użyciu aktualizacje są rzadkie.
- Przebieg w CI GitHub Actions — nie uruchamiany (brak `gh`); lokalnie Windows zielony.

## Ledger

Poprawki: sesja fix W1-T2 (2026-12-18), gałąź `feat/sc-1-funkcje-konfigurowalne`.

| ID | Werdykt | Dowód | Commit |
|---|---|---|---|
| M1 | REFUTED | Mutant z review (`ReadAsync` bez `EnterAsync`, guard = `MemoryStream`, `JsonDeployStateStore.cs:41`) uruchomiony na całej klasie: `dotnet test --filter FullyQualifiedName~JsonDeployStateStore` → `Failed: 1, Passed: 12` — czerwony `UpdateAsync_StateLockHeldLongerThanTheTimeout_ReturnsStateNotSaved` (`JsonDeployStateStoreTests.cs`: odczyt przy zajętym pliku blokady stanu musi dać `stateUnreadable`, mutant daje `stateMissing`). Niezmiennik „czytelnik magazynu pod blokadą pliku stanu” jest chroniony testem; review uruchomił mutanta tylko z filtrem jednego testu. Czytelnik omijający magazyn w przyszłym tasku to sprawa review tamtego taska, nie testu magazynu. | — |
| M2 | CONFIRMED | Mutant `if (unreadable is not null && false)` (`JsonDeployStateStore.cs:63`) → `--filter FullyQualifiedName~Operations` zielony (jak w review). Nowy test `UpdateAsync_ExistingFileCannotBeRead_RefusesToWriteAndKeepsTheFile` (plik stanu trzymany z `FileShare.Delete`): zielony na obecnym kodzie, czerwony z mutantem (`Expected updateCalled to be False … but found True`). Uwaga: z mutantem podmiana i tak pada (uchwyt bez dzielenia zapisu), więc zęby daje asercja „funkcja aktualizacji nie wywołana”. Kod był poprawny — poprawka = test. | dfbdcac |
| M3 | CONFIRMED | Nowy test `AppendAsync_WhileAReaderBlocksWriting_KeepsTheEntryInAnOverflowFileOfTheSameDay` (czytelnik `FileShare.Read` w trakcie `AppendAsync`) na starym kodzie: `Expected TargetsOfDay(Today) to be a collection with 2 item(s), but {"App A"}`. Poprawka w `FileOperationLog.AppendWithRetryAsync`: po wyczerpaniu ponowień wpis trafia do nowego pliku przelewowego tego dnia `operations-<yyyyMMdd>-<32 hex>.log` (`FileMode.CreateNew`, żaden inny uchwyt go nie trzyma), więc wpis nie ginie przy żadnym czytelniku; retencja czyta datę także z plików przelewowych; `IOperationLog` i `ConfigurationFiles` opisują czytelnikom (T5, T6): czytaj wszystkie `operations-<yyyyMMdd>*.log` dnia i otwieraj z `FileShare.ReadWrite`. Po poprawce zielone (też `…NextAppendAfterTheReaderGoesToTheDailyFile` i retencja plików przelewowych). Mutant `FileShare.ReadWrite` dalej wykrywany przez test dwóch procesów (2/2 czerwone). | 3ea6468 |
| M4 | CONFIRMED | Odczyt: helper `log-append` loguje `TimeProvider.System` (`TestHelper/Program.cs`), test liczył nazwę pliku z `DateTimeOffset.Now` po `DONE`, a `FileOperationLog` wybiera plik po dacie każdego wpisu. Sonda deterministyczna: helper dostał opcjonalny zegar startujący `2026-12-18T23:58:00Z` i przesuwany o 1 s na odczyt (`SteppingTimeProvider`); test czytający jeden plik z daty po zakończeniu (`operations-20261219.log`) → `Expected targets to contain 600 item(s), but found 360`. Poprawka: test zawsze przechodzi przez północ (zegar helperów), sprawdza istnienie obu plików dnia i czyta wpisy obu dni → zielony 3/3. | 3ea6468 |
