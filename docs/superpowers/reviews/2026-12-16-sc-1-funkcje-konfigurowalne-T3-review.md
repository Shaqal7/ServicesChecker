VERDICT: APPROVE WITH CHANGES
FINDINGS: B=0 I=1 M=2
REPORT: docs/superpowers/reviews/2026-12-16-sc-1-funkcje-konfigurowalne-T3-review.md

# SC-1 T3 — review taska (size L, reviewer zamiast Codexa)

- **Zakres:** `2938e7f..0e36f4b` (commit `0e36f4b feat: fetch packages into the working folder (SC-1 T3)`), 8 plików, +1885.
- **Kontrakt:** plan `docs/superpowers/plans/2026-12-16-sc-1-funkcje-konfigurowalne.md` § T3 + Review Focus 5; spec §4.3 (`target`), §4.6 (tożsamość), §5.2, §5.6, §5.7, AC2.
- **Codex:** not run (brak codex CLI na tym komputerze); ten raport jest ścieżką zastępczą.
- **Worktree review:** `E:\PROJECTS\.net\ServicesChecker-avalonia\worktrees\review-sc-1-T3` (detached `0e36f4b`). Sondy wstawione tymczasowo do `PackageFetchServiceTests.cs`, mutant w `PackageFetchService.cs`; oba pliki przywrócone `git checkout`, `git status --short` pusty. Treść sond: `sesje\2026-12-16\SC-1\scratch\W1\review-T3\probes.cs.txt`. Katalog tymczasowy po sondzie z junction usunięty.

## Weryfikacja nagłówka implementera

| Twierdzenie | Wynik | Dowód |
|---|---|---|
| build 0 błędów | potwierdzone | `DOTNET_CLI_UI_LANGUAGE=en dotnet test ServicesChecker.sln` — build przeszedł (ostrzeżenia CA1416/CS0219 sprzed taska) |
| Domain 73/73 | potwierdzone | `Passed! - Failed: 0, Passed: 73, Skipped: 0, Total: 73` |
| Infrastructure 286 + 27 / 313 | potwierdzone | `Passed! - Failed: 0, Passed: 286, Skipped: 27, Total: 313` |
| UI 205 + 3 / 208 | potwierdzone | `Passed! - Failed: 0, Passed: 205, Skipped: 3, Total: 208` |
| PackageFetchServiceTests 46/46 | potwierdzone (1 przebieg) | `--filter FullyQualifiedName~PackageFetchService` → `Passed: 46, Total: 46` |
| Odstępstwo 1 (`PackageFetchResult` zamiast rozszerzania `OperationReport`) | akceptowalne | raport + tożsamość + wersja + ścieżka; plan wymaga „raport z tożsamością i wyświetlaną wersją” — spełnione |
| Odstępstwo 2 (anulowanie = raport `Failed`/`cancelled`, nie wyjątek; fetch-all kończy po bieżącym źródle) | akceptowalne | zgodne z dokumentacją `IPackageFetchService`; testy `Fetch_CancelledDuringCopy_*`, `FetchAll_Cancelled_*` |
| Odstępstwo 3 (`FetchUnderLockAsync` bez wpisu do dziennika) | akceptowalne | `RunAsync(..., log: false, ...)`; obowiązek wpisu przechodzi na T4 („Aktualizuj”) — T4 musi to zrobić |
| Odstępstwo 4 (`wholeFolder` bez wersji) | akceptowalne | spec §4.6 nie definiuje wersji dla `wholeFolder` jednoznacznie |
| Odstępstwo 5 (ostrzeżenia odczytu stanu i `stagingNotRemoved` nie zmieniają statusu; tylko `stateNotSaved` → `Warning`) | akceptowalne | `PackageFetchService.cs:669-690` |
| Odstępstwo 6 (pomijanie reparse points przy kopii i tożsamości) | akceptowalne | `AllFilesRecursive.AttributesToSkip = ReparsePoint` |
| Odstępstwo 7 (cudzy staging sprzątany tylko dla źródeł spoza konfiguracji i tylko przy wolnej blokadzie) | akceptowalne | węższe niż plan („osierocone `_staging` sprzątane na początku operacji”), ale bezpieczne między procesami; resztki skonfigurowanych źródeł sprząta ich własne pobranie (`RecoverOwnStaging`). Test `Fetch_OrphanStagingOfAnotherSource_IsRemovedOnlyWhenItsLockIsFree` |

## Znaleziska

### I1 — IMPORTANT: ścieżka cofnięcia podmiany (powrót starego `target`) nie jest pokryta żadnym testem
- **Miejsce:** `src/ServicesChecker.Infrastructure/Operations/PackageFetchService.cs:646-659` (gałąź `if (movedOld && !Directory.Exists(target)) Directory.Move(previous, target)`), wobec niezmiennika planu „błąd podmiany nie zostawia pustego `target` (… błąd → powrót starego)” i Review Focus 5 („poprzedni wynik nietknięty przy każdym błędzie”).
- **Scenariusz:** ktoś usuwa albo psuje powrót starego folderu (np. zmienia kolejność, warunek, albo `finally` zaczyna kasować `previous`). Pierwsze przeniesienie (`target` → `previous`) się udaje, drugie (`content` → `target`) pada (np. antywirus/indeksator trzyma plik w stagingu) — użytkownik zostaje bez `packagesRoot\<target>`, a testy są zielone. Jedyny test błędu podmiany (`Fetch_TargetFileInUseDuringReplace_FailsAndKeepsPrevious`) blokuje plik w STARYM `target`, więc pada już pierwsze przeniesienie i gałąź powrotu nigdy się nie wykonuje.
- **Dowód (mutant):** `sed` na `PackageFetchService.cs:648` → `if (false && movedOld && !Directory.Exists(target))`; `dotnet test --filter FullyQualifiedName~PackageFetchService` → `Passed! - Failed: 0, Passed: 46, Total: 46`. Mutant cofnięty.
- **Dowód (zachowanie obecnego kodu jest poprawne):** sonda `Probe_SecondRenameFails_OldTargetRestored` — w zwrotnym wywołaniu postępu otwiera `a.txt` w `_staging\...\content` z `FileShare.Read`, więc pada drugie przeniesienie. Wynik: `status=Failed errors=replaceFailed(...\work\Config, Access to the path '...\content' is denied.); stateMissing; stagingNotRemoved(...)`, `AssertPreviousUntouched("Config")` zielone. Kod działa; brakuje testu, który to utrwala (sonda pokazuje, że da się go napisać tanio, bez wstrzykiwania zależności).

### M1 — MINOR: kontrola „`target` ściśle pod `packagesRoot`” jest tylko leksykalna; junction w folderze roboczym wyprowadza zapis poza niego
- **Miejsce:** `PackageFetchService.cs:141-164` (`ResolveTarget`), użyte w `:213` i `:625`.
- **Scenariusz:** w `packagesRoot` istnieje junction (np. `work\sub` → `D:\inny`), a `target` = `sub\AppA` (przechodzi walidator T1 i `ResolveTarget`). Pobranie tworzy i podmienia `D:\inny\AppA`, czyli poza folderem roboczym. Wymaga junction założonego lokalnie przez użytkownika (profil z udziału sam go nie utworzy), dlatego MINOR; spec §4.3 mówi „po rozwinięciu leży pod folderem roboczym” bez rozstrzygnięcia, czy chodzi o ścieżkę fizyczną.
- **Dowód:** sonda `Probe_IntermediateJunction_WritesOutsideRoot` (junction przez `mklink /J`): `PROBE junction status=Success ... ext has: ...\external2\AppA, ...\external2\AppA\a.txt`.
- Dla porównania (bez znaleziska): gdy junction-em jest sam `target`, podmiana przenosi link do `previous`, a sprzątanie usuwa link bez kasowania zawartości celu — sonda `Probe_TargetIsJunction_ExternalContentSurvives` zielona (`keep.txt` w katalogu zewnętrznym zostaje).

### M2 — MINOR: brak testów dla zakorzenionych `target` i zakorzenionych wpisów ZIP (kod działa poprawnie)
- **Miejsce:** `tests/ServicesChecker.Infrastructure.Tests/Operations/PackageFetchServiceTests.cs:433-440` (tylko `..\outside`, `sub\..\..\outside`, `_staging`, `_backups\AppA`, `""`) i `:288-292` (tylko warianty `..`).
- **Scenariusz:** regresja w gałęziach `Path.IsPathRooted` (`ResolveTarget:143`, `EntryPath:582`) albo w odrzucaniu `:` (`EntryPath:578`, strumienie ADS) nie zostanie wykryta. To dokładnie przypadki z niezmiennika „`target` nie ucieka” i „wpis wychodzący poza katalog”.
- **Dowód:** sondy zielone na obecnym kodzie — `Probe_RootedTarget` (`\outside`, `C:outside`, absolutna ścieżka) → `targetOutsideRoot`; `Probe_ZipRootedEntries` (`/evil.txt`, `C:/evil.txt`, `good.txt:ads`, `//server/share/evil.txt`) → `archiveEntryOutsideTarget`, poprzedni wynik nietknięty, staging pusty. Testy repo tych wejść nie zawierają (grep po `InlineData` w pliku testów).

## Pokrycie: niezmienniki i pułapki T3

| Punkt planu | Stan | Jak / gdzie |
|---|---|---|
| `packagesRoot` nieustawiony albo nieistniejący po próbie utworzenia → błąd bez zmian | sprawdzone | kod `:206-210`, `:254-262`; testy `Fetch_PackagesRootNotSet_*`, `Fetch_PackagesRootCannotBeCreated_*` (zielone) |
| wybór tylko z górnego poziomu `source` | sprawdzone | `EnumerateFiles()/EnumerateDirectories()` bez rekursji `:353,:366,:379`; test `Fetch_PatternOnlyMatchesTopLevelCandidates` |
| ukryte pomijane | sprawdzone | `Newest:408`; test `Fetch_HiddenFolder_IsSkipped` |
| remis po kluczu → nazwa malejąco | sprawdzone | `Newest:411-422`; test `Fetch_TieOnSortKey_HighestNameWins` |
| `inner` wiele dopasowań → najnowszy wg modyfikacji | sprawdzone | `:379`; test `Fetch_NewestFolderWithInner_*` ma 2 dopasowania (Jan/Feb) + nie-dopasowany nowszy `Other.zip` |
| tożsamość wg §4.6 (file: nazwa+rozmiar+mtime; folder: nazwa+utworzenie+inner nazwa/rozmiar albo liczba plików/rozmiar) | sprawdzone | `FileIdentity:426`, `FolderIdentity:433-448` zgodne ze spec; tożsamość liczona przed listą plików do kopii (folder dopisywany w trakcie → ponowne pobranie, nie odwrotnie) |
| brak tożsamości po którejkolwiek stronie = różne; `wholeFolder` zawsze kopiowany | sprawdzone | warunek `picked.Identity is not null` `:279`; test `Fetch_WholeFolderTwice_IsCopiedBothTimes` |
| tuż przed podmianą kontrola `target` pod `packagesRoot` | sprawdzone (leksykalnie) | `Replace:625-630`; zob. M1 (junction) i M2 (brak testów zakorzenionych) |
| rozpakowanie odrzuca całe archiwum przy wpisie poza katalog; uszkodzony ZIP = błąd | sprawdzone | `ExtractAsync:516-573` waliduje wszystkie wpisy przed zapisem; testy `Fetch_ZipWithEntryOutsideTarget_*` (4 warianty `..`, sprawdzają też brak `good.txt`), `Fetch_CorruptedZip_*`; sondy rooted/ADS/UNC zielone |
| podmiana: stary usuwany dopiero po przygotowaniu nowego; błąd → powrót starego | sprawdzone (kod i sonda), **test brak** | `Replace:632-666`; zob. I1 |
| staging zawsze sprzątany (anulowanie, wyjątek); osierocone sprzątane na początku | sprawdzone | `finally :305-309`; `RecoverOwnStaging :696`, `RemoveAbandonedStaging :726`; testy `Fetch_CancelledDuringCopy_*`, `Fetch_Orphan*`, `Fetch_PreviousTargetLeftInStagingByACrash_*`; sonda `Probe_CancelDuringExtract` zielona. Wyjątek świadomy: `ReplaceRestoreFailed` zostawia staging z `previous` (do odzysku przy następnym pobraniu) |
| blokada `source:<nazwa>` na czas operacji; zajęta → „operacja w toku” | sprawdzone | `:227-247` (zwalniana w `finally`); testy `Fetch_SameSourceInParallel_*` (różna wielkość liter), `Fetch_SourceLockedByAnotherProcess_*` (drugi proces), `Fetch_ReleasesTheLockAfterAFailure` |
| sprzątanie cudzego stagingu nie zakłóca biegu w innym procesie | sprawdzone (kod) | sonda blokady `LockFile.TryOpen(locks\<stem>.lock)` w tym samym katalogu `locks` co `FileOperationLock` (`GetAppDirectory()` + `LocksDirectoryName`); nazwa = `FileNameFor` bez rozszerzenia, regex `^source-[a-z0-9_-]*-[0-9a-f]{16}$` zgodny z formatem `FileNameFor` |
| niepowodzenie jednego źródła w „pobierz wszystko” nie przerywa pozostałych | sprawdzone | `FetchAllAsync:113-118`; test `FetchAll_OneSourceUnavailable_OtherSourcesAreFetched` |
| stan bez zmian przy błędzie/anulowaniu; zapis tożsamości dopiero po podmianie, nieanulowalny | sprawdzone | `SaveStateAsync:669-690` (`CancellationToken.None`), wołany tylko gdy status ≠ `Failed`; testy sprawdzają `State.Sources` puste po błędach |
| stdout | sprawdzone | grep po diffie: brak `Console.`; diagnostyka przez `Trace.WriteLine` (domyślny listener = debugger, nie stdout) |
| dane organizacji w diffie i commicie | sprawdzone | grep po `git diff 2938e7f..0e36f4b` i komunikacie commita (wzorzec nazw spoza repo, z archiwum sesji): 0 trafień |

## Pokrycie: testy z listy planu

| Test z planu | Stan | Test w repo |
|---|---|---|
| `newestFolder` najpóźniej utworzony, kopia | jest | `Fetch_NewestFolder_CopiesFolderWithLatestCreationTime` |
| `newestFolder` + `inner` rozpakowuje | jest | `Fetch_NewestFolderWithInner_ExtractsMatchingZipFromPickedFolder` |
| `newestFile` najnowszy ZIP wg modyfikacji | jest | `Fetch_NewestFile_ExtractsNewestZipByModificationTime` |
| `wholeFolder` kopiuje całość | jest | `Fetch_WholeFolder_CopiesTheWholeDirectory` |
| `orderBy: name` | jest | `Fetch_OrderByName_PicksTheHighestName` |
| udział niedostępny → błąd z katalogiem, poprzedni nietknięty, inne pobrane | jest | `Fetch_SourceUnavailable_*` + `FetchAll_OneSourceUnavailable_*` |
| pusty katalog → „brak pasujących”, poprzedni nietknięty | jest | `Fetch_EmptySourceDirectory_*` |
| uszkodzony ZIP → błąd, staging usunięty, poprzedni nietknięty | jest | `Fetch_CorruptedZip_*` |
| ZIP z `..\` → odrzucony bez zapisu poza katalogiem | jest | `Fetch_ZipWithEntryOutsideTarget_*` (4 warianty); brak wariantów zakorzenionych — M2 |
| anulowanie w trakcie kopii → poprzedni nietknięty, staging usunięty | jest | `Fetch_CancelledDuringCopy_*` (anulowanie przy rozpakowaniu: tylko sonda) |
| ta sama tożsamość → „aktualne”, `force` kopiuje | jest | `Fetch_SameIdentity_IsUpToDateWithoutCopying_AndForceCopiesAgain` (+ `Fetch_SameIdentityButTargetMissing_CopiesAgain`) |
| `newestFolder` z nowym plikiem → pobrany ponownie | jest | `Fetch_NewestFolderGainedAFileAfterFetch_IsFetchedAgain` |
| `wholeFolder` za drugim razem znów kopiowany | jest | `Fetch_WholeFolderTwice_IsCopiedBothTimes` |
| `target` spoza folderu (z pominięciem walidatora) → błąd bez zmian | jest | `Fetch_TargetNotStrictlyUnderWorkingFolder_*` (bez wariantów zakorzenionych — M2) |
| `packagesRoot` nieustawiony → błąd bez zmian | jest | `Fetch_PackagesRootNotSet_*` |
| równoległe pobranie tego samego źródła → drugie „operacja w toku” | jest | `Fetch_SameSourceInParallel_*`, `Fetch_SourceLockedByAnotherProcess_*` |
| (spoza listy) błąd drugiego przeniesienia przy podmianie → powrót starego | **brak** | I1 |

Testy bez zębów: nie znalazłem; asercje sprawdzają kod błędu, zawartość poprzedniego `target`, pusty staging i stan. Jedyny mutant, który przeżył, to I1.

## Nie sprawdzone

- Długie ścieżki (staging dokłada ok. 80 znaków do ścieżki pliku względem `target`) — nie sondowane.
- Archiwa z nieobsługiwaną metodą kompresji / szyfrowane — nie sondowane; ewentualny wyjątek spoza `InvalidDataException`/IO trafia do ogólnego `catch` w `RunAsync` (`unexpectedError`), a `finally` sprząta staging (przegląd kodu).
- Konfiguracja, w której `source` (`wholeFolder`) obejmuje `packagesRoot` — nie sondowane (walidator T1 tego nie zabrania; poza kontraktem T3).
- Testy wielokrotne (flakiness) — jeden przebieg pełnego zestawu i jeden filtra `PackageFetchService` (+1 z mutantem).

## Ledger

Poprawki: sesja fix W1-T3 (2026-12-18), gałąź `feat/sc-1-funkcje-konfigurowalne`.

| ID | Werdykt | Dowód | Commit |
|---|---|---|---|
| I1 | CONFIRMED | Brak testu gałęzi powrotu starego `target` (`PackageFetchService.cs`, `Replace`, `if (movedOld && !Directory.Exists(target))`); kod poprawny. Nowy test `Fetch_NewContentCannotBeMovedIntoTarget_MovesPreviousTargetBack` (w zwrotnym wywołaniu postępu trzyma otwarty plik przygotowanej zawartości w `_staging`, więc pada drugie przeniesienie): zielony na obecnym kodzie; z mutantem `if (false && movedOld && ...)` czerwony: `Expected Directory.Exists(root) to be True because target Config should exist, but found False`. Mutant cofnięty (`git checkout`). Test sprawdza też stan bez zmian i udane ponowne pobranie ze sprzątniętym stagingiem. | 3de8401 |
| M1 | CONFIRMED | Niezmiennik planu (Review Focus 5) „`target` nie ucieka z folderu roboczego”, a kontrola `ResolveTarget` była tylko leksykalna. Nowy test `Fetch_TargetBelowAJunctionInWorkingFolder_FailsWithoutWritingThroughIt` (junction `work\sub` → katalog poza folderem roboczym, `target` = `sub\AppA`) na starym kodzie: `Expected result.Report.Status to be OperationStatus.Failed {value: 3}, but found OperationStatus.Success {value: 0}`; tak samo `Fetch_JunctionCreatedAbovePathOfTargetDuringFetch_FailsBeforeTheReplace` (junction tworzony w trakcie kopii, łapie go kontrola tuż przed podmianą). Poprawka: `ResolveTarget` odrzuca `target`, gdy istniejący folder między `packagesRoot` a `target` (bez samego `target`) jest reparse pointem (`PassesThroughLink`); kod błędu bez zmian (`targetOutsideRoot`). Sam `target` jako junction zostaje dozwolony — podmiana przenosi link i usuwa go bez pisania przez niego; utrwala to `Fetch_TargetIsAJunction_ReplacesTheLinkWithoutDeletingWhatItPointsTo`. Po poprawce `PackageFetchService` 57/57. | 62636b3 |
| M2 | CONFIRMED | Brak testów zakorzenionych `target` i wpisów ZIP; kod poprawny. Dodane `InlineData`: `target` `\outside`, `C:outside` + `Fetch_AbsoluteTarget_FailsWithoutChanges`; wpisy `/evil.txt`, `C:/evil.txt`, `//server/share/evil.txt`, `good.txt:stream`. Zielone na obecnym kodzie. Mutanty (każdy cofnięty): bez odrzucania `:` w `EntryPath` → czerwony `good.txt:stream`; `ResolveTarget` bez `IsPathRooted` i z `Path.Join` → czerwone `\outside`, `C:outside`, absolutny; `EntryPath` bez `IsPathRooted` i z `Path.Join` → czerwone `/evil.txt`, `//server/share/evil.txt`. Samo usunięcie `IsPathRooted` w `ResolveTarget` przeżywa (zielone 54/54): kontrola prefiksu po `Path.Combine` już odrzuca zakorzenione wejścia, więc ta gałąź to druga linia obrony bez obserwowalnej różnicy. | 3de8401 |
