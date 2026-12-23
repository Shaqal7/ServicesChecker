VERDICT: APPROVE WITH CHANGES
FINDINGS: B=0 I=0 M=2
REPORT: docs/superpowers/reviews/2026-12-16-sc-1-funkcje-konfigurowalne-T5-review.md

# SC-1 T5: review serwera MCP (`--mcp`)

- Zakres: `11eee83..56989b1` (commit 56989b1), worktree review w trybie detached HEAD na 56989b1.
- Recenzent: `reviewer` (Opus), ścieżka zastępcza, bo Codex nie został uruchomiony (na tym komputerze nie ma codex CLI).
- Kontrakt: plan, task T5 (Cel, Interfejsy, Niezmienniki i pułapki, Testy) i Review Focus pkt 3; spec §5.8, §7, AC7.

## Weryfikacja nagłówka implementera

| Twierdzenie | Wynik | Dowód |
|---|---|---|
| `dotnet test`: Domain 73/73, Infra 393+27 skip/420, Mcp 118/118, UI 356+3 skip/359 | POTWIERDZONE | `DOTNET_CLI_UI_LANGUAGE=en dotnet test ServicesChecker.sln` w worktree review: `Passed! ... 73 ... Domain`, `Passed: 393, Skipped: 27, Total: 420`, `Passed: 118 ... Mcp.Tests`, `Passed: 356, Skipped: 3, Total: 359` |
| single-file publish bez trimmingu działa w trybie `--mcp` | POTWIERDZONE | `dotnet publish src/ServicesChecker.UI -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false` do katalogu scratch, potem na stdin: initialize, initialized, tools/list, get_status, stop_service "Spooler", a po 4 s EOF. Wynik: `exit=0`, 4 linie stdout, 0 bajtów stderr, pierwsze bajty `{"r` (bez BOM), każda linia parsuje się jako JSON (`all json`); stop_service "Spooler" → `isError:true`, „Unknown Windows service … Available Windows services: none”. Katalog publikacji usunięty. |
| org-grep | POTWIERDZONE | `org-grep matches: 0` |
| Uwaga implementera: test zamknięcia stdin przechodzi przy wyłączonym `McpShutdownService` | przyjęte (nie powtarzałem mutanta); omówione w M2 |

## Znaleziska

### M1. MINOR: anulowane wywołanie narzędzia nie zostawia wpisu w dzienniku operacji
- **Miejsce:** `src/ServicesChecker.Mcp/McpToolService.cs:213-224` (`catch (Exception ex) when (ex is not OperationCanceledException)` i dopiero za nim `await LogCallAsync(...)`).
- **Scenariusz:** klient anuluje `get_status` (`notifications/cancelled`) albo kończy sesję w trakcie, a token anulowania dochodzi do `StatusText.BuildAsync` / `GetAsync`. `OperationCanceledException` przechodzi przez `RunAsync` bez zapisu, więc w dzienniku nie ma żadnego wpisu `mcp:get_status`. Spec §5.8 i niezmiennik T5 mówią: każde wywołanie narzędzia (nazwa, argumenty, status) trafia do dziennika. Dotyczy to praktycznie tylko `get_status`, bo jako jedyne narzędzie przekazuje token klienta; operacje zmieniające stan dostają `CancellationToken.None`, a `DeploymentService.RunAsync` łapie każdy wyjątek. Dlatego MINOR.
- **Dowód (sonda, plik usunięty):** test jednostkowy na `ToolHarness`, w którym `Services.GetStatusAsync` anuluje token i rzuca `OperationCanceledException`, a potem asercje `act.Should().ThrowAsync<OperationCanceledException>()` i `harness.Recorded.Reports.Should().BeEmpty()`. Wynik: `Passed! - Failed: 0, Passed: 1` (wywołanie bez wpisu w dzienniku).

### M2. MINOR: jawne czekanie `McpShutdownService` nie jest pilnowane żadnym testem, który by się wywrócił po jego zepsuciu
- **Miejsce:** `src/ServicesChecker.Mcp/McpShutdownService.cs:20-25`, `src/ServicesChecker.Mcp/McpServiceCollectionExtensions.cs:21-22` (komentarz o kolejności zatrzymywania hosted services).
- **Stan:** gwarancję „trwająca operacja kończy się przed wyjściem procesu” pilnuje test e2e `S40_ClientEndsTheSessionDuringDeploy_...` i ten test ma zęby. `postDeploy` śpi 3 s, a test zaraz po wyjściu procesu sprawdza `marker.done`, `installedSucceeded=true`, brak kopii `pending` i wpisy w dzienniku. Wcześniejsze wyjście procesu wywróciłoby go, bo proces potomny nie zdążyłby zapisać `.done`. Ocena wynika z analizy kodu testu; mutanta „SDK nie czeka” nie da się zbudować bez zmiany SDK. Według noty implementera dziś czeka samo SDK 2.4.1. Własnego mechanizmu (rejestracja przed serwerem MCP, `StopAsync` czekający na `WaitForIdleAsync`) nie sprawdza w prawdziwym hoście żaden test. `Shutdown_WaitsForTheRunningOperation` testuje tylko `McpCallTracker`.
- **Skutek:** to luka w testach, nie błąd zachowania. Jeśli przyszłe SDK przestanie czekać, a rejestracja albo kolejność okaże się zła, wywróci się test e2e, więc regresja nie przejdzie po cichu. Komentarz o kolejności pozostaje jednak niezweryfikowanym twierdzeniem.

## Hipotezy ze skanu bezpieczeństwa (werdykty)

- **H1 (brak bramki potwierdzenia jak w GUI):** NIE JEST ZNALEZISKIEM. Spec §5.8 wymaga dla narzędzi zmieniających stan tylko adnotacji destrukcyjności, a potwierdzenie z listą usług (§5.9) dotyczy UI. Sprawdzone: test `S28_SessionWithMcpClient_...` i rejestracja w `ServicesCheckerTools.cs:41-91` (`Destructive = true` na sześciu narzędziach, `ReadOnly = true` na `get_status`). Ponowny odczyt konfiguracji między sprawdzeniem nazwy a odczytem w serwisie: `McpToolService.RunAsync` woła `GetAsync(refreshProfile: true)`, a `DeploymentService.DeployAsync` (`DeploymentService.cs:136-146`) czyta ponownie `GetAsync()` (profil z ostatniego wczytania, pliki lokalne z dysku) i drugi raz rozwiązuje nazwę przez `Resolve`. Gdy nazwa zniknęła, serwis zwraca raport `Failed`. Gdy zmieniła się definicja, wykonuje bieżącą definicję z zaufanego profilu. MCP nie pokazuje klientowi definicji, więc nie ma z czym wiązać odcisku. Spec nie zostawia tu luki.
- **H2 (diff i wyjście komendy w wynikach MCP):** NIE JEST ZNALEZISKIEM DLA T5. `ReportTextFormatter.Report` (`ReportTextFormatter.cs:65-103`) zwraca dokładnie zawartość raportu, czyli to samo, co trafia do dziennika i panelu raportu. Ograniczenia pochodzą od producenta raportu (T4): plik binarny daje `Binary: true` bez linii diffu (`DeploymentService.cs:714-718`); diff ma najwyżej 100 linii po najwyżej 500 znaków (`DeploymentOptions.MaxDiffLines/MaxDiffLineLength`, `LineDiff.Compute`); wyjście komendy to ostatnie 200 linii (`MaxOutputLines`, `ProcessRunner.LastLines`). Poza raportem nic nie wycieka: `StatusText` nie zawiera treści plików ani zmiennych środowiska, tylko ścieżkę profilu i informację, że pochodzi ze zmiennej. Uwaga spoza zakresu T5 (T4, bez liczenia jako znalezisko): długość pojedynczej linii wyjścia komendy nie ma limitu ani w raporcie, ani w MCP.
- **H3 (argumenty `postDeploy` w powiadomieniach o postępie):** NIE JEST ZNALEZISKIEM. Sonda e2e z `progressToken` pokazała powiadomienie `"App A: Run <exe> sleep \"…\" 3000 \"…\""`. Ten sam tekst kroku jest w raporcie (`Step_` z tym samym kodem) i w dzienniku. Spec §7 traktuje profil jak zaufany skrypt, UI pokazuje komendę w potwierdzeniu i nic nie zabrania pokazywania argumentów. Powiadomienia nie ujawniają więcej niż raport.

## Pokrycie: niezmienniki i pułapki T5

| Punkt | Status | Jak / gdzie |
|---|---|---|
| stdout tylko dla protokołu: logi na stderr, żadnego `Console.Write`, UTF-8 bez BOM | SPRAWDZONE | `McpServerHost.cs:52-76` (`Console.SetOut(Console.Error)`, `LogToStandardErrorThreshold = Trace`, `SuppressStatusMessages`). `git grep` po `src` (poza UI) za `Console.(Write\|Out\|OpenStandard\|SetOut)`: trafia tylko `SetOut`. `Trace.*` idzie wyłącznie do `DefaultTraceListener` (nie ma `ConsoleTraceListener`), `FileOperationLog.ReportFailure` pisze na `Console.Error`. Test `RawMcpSession` wykrywa BOM i każdą linię spoza JSON-RPC. Publish single-file: brak BOM, każda linia to JSON. |
| przechodnio: usługi infrastruktury i procesy potomne | SPRAWDZONE | `Process` w `src` (poza UI) mają tylko: `ProcessRunner` (stdin/stdout/stderr przekierowane, stdin od razu zamknięty), `DockerCommandRunner` (stdin NIE przekierowany, ale z MCP nieosiągalny: grep `IDockerCommandRunner\|IDockerContainerManager` pokazuje użycie tylko w `DockerFeatureService` i UI) oraz `GitHubUpdateService` (tylko GUI). Test S40 (`read-stdin`, „READ 0”, `InvalidLines` puste) wywróciłby się bez przekierowań. Hipoteza bez sprawdzenia, poza zakresem: `Process.Start` dziedziczy uchwyty dziedziczne rodzica (`bInheritHandles`). To nie psuje protokołu, bo potomek nie zna tych uchwytów jako std. |
| WinExe z przekierowanymi uchwytami, test na zbudowanym exe | SPRAWDZONE | `McpApplication` kopiuje wyjście UI i uruchamia `ServicesChecker.exe` (`OutputType=WinExe`, `AssemblyName=ServicesChecker`), plus moja sonda na publish single-file. |
| konfiguracja wczytywana przy każdym wywołaniu; brak konfiguracji → puste listy i komunikat | SPRAWDZONE | `McpToolService.cs:215` (`refreshProfile: true`), repozytoria JSON czytają plik przy każdym `GetAsync` (`JsonServiceRepository.cs:35`, `JsonPackagesConfigRepository.cs:30`). Testy `S29_WithoutAnyConfiguration_...` (e2e) i `S29_GetStatus_WithoutAnyConfiguration_...`; publish: „Nothing is configured”. |
| `start/stop_service` tylko dla usług Windows; REST odrzucany; blokada `deployment:` → „operacja w toku” | SPRAWDZONE | `McpToolService.cs:137-194`: do usługi przekazywana jest nazwa z konfiguracji, nie od klienta. Testy `StartService_RestEndpoint_...`, `StartService_NameOutsideConfiguration_...`, `StopService_ServiceOfADeploymentInProgress_...`, `StopService_..._HoldsTheDeploymentLockWhileStopping`. |
| każde wywołanie w dzienniku z T2 | CZĘŚCIOWO | Wywołania udane, odrzucone i z błędem są logowane (`EveryToolCall_IsLogged...`, `StopService_LeavesAnEntry...`, e2e `mcp:deploy`). Anulowane nie są: M1. |
| zamknięcie stdin: nowe wywołania odrzucane, trwająca operacja kończy się przed wyjściem | SPRAWDZONE | e2e S40 i moja sonda e2e: `deploy` z `progressToken`, zamknięcie stdin w trakcie `postDeploy`, `EXIT 0`, pusty stderr, `installedSucceeded:true`, kopia `complete`, w dzienniku brak `unexpectedError`. Powiadomienia po zamknięciu transportu nie przerywają wdrożenia. Odrzucanie: `Call_AfterShutdownBegan_...`. Jawny mechanizm: M2. |
| brak narzędzi przyjmujących ścieżki, komendy, nazwy procesów | SPRAWDZONE | `ServicesCheckerTools.cs`: parametry to tylko `name`, `names[]`, `force`, a `progress` wstrzykuje SDK. Test `Registration_ToolArgumentsAreOnlyConfigurationNamesAndFlags`; nazwy dopasowywane do list z konfiguracji (`Find`). |
| wspólne DI (`AddInfrastructure`) bez Avalonii | SPRAWDZONE | `McpServiceCollectionExtensions.cs:15`, `ServicesChecker.Mcp.csproj` referencjonuje tylko Infrastructure. `Program.cs`: gałąź `--mcp` przed `RunGui` (`NoInlining`). Test `Registration_UsesTheSharedInfrastructureRegistration`. |
| publikacja single-file bez trimmingu | SPRAWDZONE | `release.yml:58-60` (`PublishSingleFile=true`, `PublishTrimmed=false`) i moja sonda publish (7 narzędzi w tools/list, wywołania działają). |
| test e2e: kopia builda UI z własną konfiguracją obok exe | SPRAWDZONE | `McpApplication.cs:24-77`, `UiOutputDirectory` z `AssemblyMetadata`, sesja usuwa `SERVICESCHECKER_PROFILE`. |

## Pokrycie: testy wymienione w T5

| Test z planu | Status | Gdzie |
|---|---|---|
| klient MCP uruchamia prawdziwy exe, 7 narzędzi z opisami i adnotacjami | JEST | `McpExecutableTests.S28_SessionWithMcpClient_...` (klient SDK) |
| `get_status`: profil i lokalne z pochodzeniem | JEST | `S1_GetStatus_...` (e2e i jednostkowy) |
| nazwa spoza konfiguracji → błąd z listą i brak wywołań | JEST | `S29_Deploy_NameOutside...`, `UpdateAndRollback_...`, `FetchPackages_OneNameOutside...` (`VerifyNoOperationCalls`), e2e `S28_S29_...` |
| `start_service` na endpoint REST → błąd | JEST | `StartService_RestEndpoint_ReturnsToolError` |
| brak konfiguracji → puste listy i komunikat | JEST | e2e i jednostkowy S29 |
| `fetch_packages` na prawdziwych plikach zwraca raport | JEST | `FetchPackages_OnRealFiles_...` (e2e) |
| `deploy` z atrapą usług zwraca `Success` | JEST, ze słabszym zakresem | `Deploy_WithFakeServices_...` mockuje cały `IDeploymentService`, więc sprawdza tylko formatowanie. Prawdziwy `Success` na `DeploymentService` daje e2e S40, bez `stopServices`. Nie liczę jako znaleziska. |
| brak uprawnień → błąd z powodem | JEST | `S29_StopService_WithoutRights_...`, `Deploy_FailedReport_IsToolErrorWithReason` |
| stdout wyłącznie JSON-RPC w całej sesji | JEST | `InvalidLines.Should().BeEmpty()` w każdym teście e2e na `RawMcpSession` |
| `postDeploy` piszący na stdout i czytający stdin nie psuje sesji | JEST | `S40_PostDeployThatWritesStdoutAndReadsStdin_...` |
| `stop_service` zostawia wpis w dzienniku | JEST | `StopService_LeavesAnEntryInTheOperationLog` |
| `stop_service` usługi wdrożenia w toku → „operacja w toku” | JEST | `StopService_ServiceOfADeploymentInProgress_...` |
| zamknięcie stdin w trakcie `deploy` → dokończone, stan spójny | JEST, ma zęby | `S40_ClientEndsTheSession...`; uwaga M2 |
| GUI zamknięte nie wpływa | JEST | każdy test e2e startuje proces samodzielnie |

## Czego nie sprawdzałem

- Nie zbudowałem mutanta, w którym SDK nie czeka na trwające żądania (wymagałoby zmiany biblioteki). Ocenę zębów testu S40 opieram na analizie jego kodu.
- Nie sprawdzałem kolejności powiadomień o postępie przy równoległych wysyłkach SDK (fire-and-forget). W sondzie przyszły po kolei 1–8.
- Nie sprawdzałem dziedziczenia uchwytów dziedzicznych przez procesy potomne. To hipoteza bez wpływu na czystość protokołu.
- Nie testowałem prawdziwych usług Windows (brak uprawnień). Mapowanie `AccessDenied` sprawdza tylko test jednostkowy na mocku.

Sondy (`ZzReviewProbeT5.cs`, `ZzReviewProbeT5Unit.cs`) usunięte z worktree review; `git status --short` jest czysty. Katalog publikacji w scratch usunięty.

## Ledger

Poprawki po review T5 (tryb fix). Każdy test regresji uruchomiony czerwono przed poprawką, potem zielono (M2: luka testu przy poprawnym kodzie, czerwień pokazana na mutantach). M3 i M4 to rozszerzenie zakresu: M3 to uwaga recenzenta o T4 z H2, M4 pochodzi z raportu poprawek T9. Całość po poprawkach (`dotnet test ServicesChecker.sln`): Domain 73/73; Infrastructure 412 passed + 27 skipped / 439; Mcp 121/121; UI 364 passed + 3 skipped / 367.

| ID | Werdykt | Dowód | Commit |
|---|---|---|---|
| M1 | CONFIRMED | `McpToolService.cs:218` (`catch ... when (ex is not OperationCanceledException)`) przepuszczał anulowanie przed `LogCallAsync`. Test `CancelledToolCall_IsStillLoggedAsCancelled` czerwony: „Expected ... Reports to contain a single item, but the collection is empty”. Poprawka: osobny `catch (OperationCanceledException)` zapisuje wpis `mcp:<tool>` ze statusem `Failed` i błędem `cancelled`, potem rzuca dalej. | df30339 |
| M2 | CONFIRMED (luka testu, kod poprawny) | Brak testu na `McpShutdownService` w prawdziwym hoście. Skład hosta przeniesiony do `McpServerHost.CreateBuilder`; nowe testy `Host_RegistersTheShutdownWaitBeforeTheMcpServer_AndNeverTimesItOut` i `HostStop_WaitsForTheRunningToolCall_EvenWithoutTheMcpServerWaiting` (host bez hosted service serwera MCP, więc bez czekania SDK). Zielone na kodzie; mutanty: usunięta rejestracja → oba czerwone; rejestracja za `WithStdioServerTransport` → pierwszy czerwony; `StopAsync` bez `WaitForIdleAsync` → drugi czerwony. Przy okazji: hosted service serwera dodaje transport, nie `AddMcpServer` (rejestracja za `WithTools` niczego nie psuje), więc komentarz o kolejności nazywa teraz transport. | c62ed33 |
| M3 | CONFIRMED (rozszerzenie zakresu, T4) | `ProcessRunner.cs` (`LastLines.Add`) przyjmował linię dowolnej długości, `ReportTextFormatter.Report` oddaje `CommandOutput` 1:1. Test `Deploy_PostDeployOutputLineLongerThanTheDiffLineLimit_IsCutInTheReport` czerwony (linia 600 znaków w raporcie). Poprawka: `CommandRequest.MaxOutputLineLength` (domyślnie 500) z `DeploymentOptions.MaxOutputLineLength`, linia ucinana jak linia diffu (`LineDiff.CutMarker`), `OutputTruncated = true`; test `RunAsync_LineLongerThanTheLimit_IsCutWithTheMarker`. Raport, dziennik i MCP biorą tekst z raportu, więc limit obejmuje wszystkie trzy. | 2cbc568 |
| M4 | CONFIRMED (rozszerzenie zakresu, raport T9 fix) | `MergedConfigurationService` → `ConfigurationValidator.FilterLocal` numerował tylko przyjęte wpisy. Test `DuplicateNameAfterARejectedEntry_IsReportedWithItsIndexInTheFile` czerwony: `services[2] "app a"` zamiast `services[3] "app a"`. Poprawka: `IServiceRepository.GetEntriesAsync` (zastępuje `GetRejectedEntriesAsync`) zwraca z jednego odczytu usługi z indeksem w pliku i wpisy odrzucone; `FilterLocalEntries` etykietuje indeksem z pliku. | 0fbe299 |
