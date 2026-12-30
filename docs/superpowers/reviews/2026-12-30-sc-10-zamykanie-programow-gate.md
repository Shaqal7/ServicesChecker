VERDICT: APPROVE WITH CHANGES
COUNTS: B=0 I=0 M=5

# SC-10: bramka nad gałęzią `feat/sc-10-zamykanie-programow`

## Zakres

- `develop...HEAD`, jeden commit `bdc3c9d`, 30 plików, +967 / −31. Ścieżka mała, bez planu; punktem odniesienia był brief.
- Codex: not run (brak codex CLI na tym komputerze). Ta bramka jest jedynym przeglądem zmiany.
- Build: `dotnet build ServicesChecker.sln`, 0 błędów.
- Testy lokalnie, sesja bez uprawnień administratora: Domain 72, Infrastructure 499 + 27 pominiętych, Mcp 148, UI 440 + 3 pominięte. Razem 1159 zielonych, 30 pominiętych.
- CI (`windows-latest`) dla tego samego commita: zielone, te same liczby. Log CI pokazuje zaliczone wszystkie testy `ProcessCloseTests`.
- Sondy i mutanty działały tylko w kopii poza worktree, na kopiach procesu testowego o unikalnych nazwach. Kopia jest usunięta. `services.exe` było wyłącznie sprawdzane: w jego przypadku `CloseAsync` kończy się przed zamykaniem czegokolwiek.

## Znaleziska

### G1 (MINOR, CONFIRMED): program w trakcie kończenia się jest uznany za zakończony, choć nadal trzyma pliki

- **Miejsce:** `src/ServicesChecker.Infrastructure/Services/InstalledProcess.cs`, `Open` (`if (HasEnded(query)) return null;` i dwa dalsze użycia) oraz `HasEnded`.
- **Mechanizm:** `HasEnded` patrzy na kod wyjścia. Windows ustawia go na początku kończenia procesu, a pliki zwalnia dopiero przy sygnalizacji uchwytu. `HasExited` w tej samej klasie słusznie czeka na sygnalizację, `Open` nie.
- **Dowód:** proces testowy z 1,5 GB pamięci, `CloseAsync` wywołane zaraz po pojawieniu się kodu wyjścia, 6 prób na 6 (trzy po `TerminateProcess`, trzy po zwykłym wyjściu):
  ```
  exit code at 0,5 ms; CloseAsync closed 0 killed 0 succeeded True returned at 125,2 ms
  with process ended=False, file writable=False; signaled by 191,5 ms, writable then True
  ```
  Mały proces: kod wyjścia po ok. 0,2 ms, zwolnienie pliku po ok. 7,5 ms.
- **Scenariusz:** użytkownik zamyka duży program i od razu wdraża albo proces po zabiciu wisi na operacji jądra. W drugim przypadku pierwsze wdrożenie słusznie zgłosi `processNotClosed`, ale ponowione uzna program za nieobecny (krok `Skipped`), zatrzyma usługi i skończy jako `RolledBack` na zablokowanym pliku. Tego wariantu z wiszącym procesem nie odtworzono, wynika z kodu.
- **Waga:** okno jest krótkie, a skutek bezpieczny (pliki wracają z kopii), dlatego MINOR. Narusza jednak wprost I2 („nigdy ciche pominięcie”), więc warto poprawić przed scaleniem.
- **Kierunek:** otwierać `query` także z `SYNCHRONIZE` i uznawać proces za zakończony dopiero po sygnalizacji. Proces kończący się, ale niezasygnalizowany, ma trafić na listę i dostać czas `ExitWait`, bez fałszywego `processAccessDenied`, gdy nie da się go już otworzyć z prawem `TERMINATE`.
- **Przy okazji:** komentarz `HasEnded` („stays listed while anybody holds a handle to it”) nie zgadza się z zachowaniem. `Process.GetProcessesByName` nie zwracało procesu zakończonego mimo otwartych uchwytów, zwracało natomiast proces w trakcie kończenia.

### G2 (MINOR, brak sprawdzenia CONFIRMED, scenariusz teoretyczny): po otwarciu procesu nie jest sprawdzane, czy to nadal program o tej nazwie

- **Miejsce:** `InstalledProcess.cs`, `Find` → `Open(process.Id, name, folders)`.
- **Mechanizm:** uchwyt przypina pid dopiero od `OpenProcess`. Między migawką `GetProcessesByName` a otwarciem pid może przejąć inny proces, a `Open` sprawdza już tylko folder.
- **Dowód:** `Open` wywołane refleksją z pid procesu testowego i nazwą `OtherProgram.exe` zwróciło obiekt z `CanClose=True`.
- **Scenariusz:** `AppA.exe` kończy się w tym oknie, a jego pid dostaje inny program z `installDir`; zostaje on zamknięty lub zabity. Prawdopodobieństwo znikome, inna instalacja jest nadal bezpieczna (folder jest sprawdzany).
- **Kierunek:** po otwarciu uchwytów pobrać listę po nazwie drugi raz i zostawić tylko pid nadal na niej obecne. Porównanie z nazwą pliku w ścieżce się nie nadaje: po zmianie nazwy działającego exe ścieżka procesu pokazuje nową nazwę (sprawdzone sondą).

### G3 (MINOR, CONFIRMED): dwa zabezpieczenia `CloseAsync` nie mają testu na prawdziwym procesie

- **Miejsce:** `src/ServicesChecker.Infrastructure/Services/ProcessRunner.cs`, `CloseAsync`; `tests/ServicesChecker.Infrastructure.Tests/Services/ProcessCloseTests.cs`.
- **Dowód:** testy `ProcessCloseTests` i `DeploymentServiceTests` pozostały zielone po każdej z tych zmian:
  1. usunięcie wczesnego wyjścia „nic nie zamykaj, gdy któregoś procesu nie wolno zamknąć”,
  2. usunięcie drugiego wyszukania, które wykrywa program uruchomiony ponownie.
- **Kod działa dobrze**, sprawdzone sondami: przy parze (proces testowy, `services.exe`) wynik to `closed 0 killed 0 denied [services.exe]`, a proces testowy działa dalej; program, który przy zamykaniu uruchamia się ponownie, trafia do `StillRunning`. Brakuje tylko ochrony przed regresją.
- **Kierunek:** dwa testy. Pierwszy: `CloseAsync([nazwa, "services.exe"], <korzeń dysku>)`, folder obejmuje oba procesy, więc zadziała też na CI z uprawnieniami administratora, o ile katalog tymczasowy leży na dysku systemowym. Drugi: polecenie procesu testowego, które po `WM_CLOSE` uruchamia własną kopię.

### G4 (MINOR, CONFIRMED dla `CloseAsync`): program uruchomiony przez junction wewnątrz `installDir` jest pomijany bez słowa

- **Miejsce:** `InstalledProcess.cs`, `Open` / `IsUnder`.
- **Dowód:** `installDir\bin` jako junction do folderu poza instalacją, program uruchomiony z `installDir\bin`: Windows podaje ścieżkę docelową, `CloseAsync` zwraca `closed 0 killed 0 ok True`, program działa dalej.
- **Scenariusz:** instalacja z podfolderem podłączonym przez junction. Raport mówi, że nic nie działało, a kopiowanie trafia przez junction na zablokowany plik i kończy się `RolledBack` (dalszy ciąg wynika z kodu, bez uruchomienia całego wdrożenia).
- **Ocena:** niezamykanie jest tu ostrożnym wyborem ze względu na I1, bo folder docelowy może należeć do innej instalacji. Zamiast zmiany zachowania wystarczy zdanie w `README.md` § Deploying.

### G5 (MINOR, PLAUSIBLE): po nieoczekiwanym wyjątku raport podaje „closed: 0, killed: 0”, choć programy mogły już zostać zamknięte

- **Miejsce:** `src/ServicesChecker.Infrastructure/Operations/DeploymentService.cs`, `CloseProcessesAsync`, gałąź `catch`.
- **Scenariusz:** `CloseAsync` zamyka program, a wyjątek rzuca dopiero drugie wyszukanie procesów. Raport, log operacji i wynik MCP twierdzą wtedy, że nic nie zamknięto. Usługi i pliki pozostają nietknięte. Wyjątku w tym miejscu nie udało się wywołać naturalnie; test `Deploy_UnexpectedErrorWhileClosingAProgram_...` utrwala zera.
- **Kierunek:** zamienić błąd drugiego wyszukania na wynik z policzonymi `Closed` i `Killed` albo przy wyjątku nie podawać liczb.

## Sprawdzone niezmienniki

| # | werdykt | jak sprawdzone |
|---|---|---|
| I1 tylko `installDir` | spełniony, uwaga G2 | Sondy na prawdziwym procesie: sąsiedni folder o wspólnym początku nazwy zostaje; `installDir` jako junction, nazwa 8.3, przedrostek `\\?\`, ukośniki `/`, inna wielkość liter i końcowy separator rozpoznane; program uruchomiony przez nazwę 8.3 rozpoznany. Mutant bez separatora w `IsUnder` zabity przez 2 testy, mutant bez rozwijania junction przez 1. Bieżący proces wykluczony w `Find` (odczyt kodu, bez testu). Uchwyt otwarty od sprawdzenia ścieżki do zabicia przypina pid |
| I2 nigdy ciche pominięcie, bez fałszywych błędów | spełniony poza G1 i G4 | Mutant pomijający nieczytelny proces zabity. 60 krótkich procesów przy 1693 równoległych `FindUnclosable`: 0 fałszywych błędów. Proces zakończony kodem 1 i 259 z otwartym uchwytem: brak błędu |
| I3 kolejność | spełniony | Odczyt `DeployLockedAsync` i `RollbackAsync`; `UpdateAsync` używa tej samej ścieżki. Mutanty „usługi przed programami” (wdrożenie i przywracanie), „zamykanie przed `NoChange`” i „przywracanie bez sprawdzenia praw” zabite. Po ostatnim punkcie anulowania używany jest `CancellationToken.None` |
| I4 `NoChange` i stare konfiguracje | spełniony | Testy `Deploy_AlreadyDeployed_ClosesNothing` (deploy, update) i `Parse_DeploymentWithoutProgramsToClose_IsAccepted`. Pusta lista kończy obie nowe metody, zanim dotkną procesów. `KillByNameAsync` po wydzieleniu `ProcessNameOf` działa jak wcześniej |
| I5 raporty, teksty, UI, MCP | spełniony, uwaga G5 | Odczyt `OperationTextFormatter`, `OperationRun`, `Strings.resx`, narzędzi MCP; testy tekstów postępu i raportu. `Cancel` blokuje się na kroku `closeProcesses` (teoria w `PackagesTabViewModelTests`). Odcisk potwierdzenia to serializacja całego wpisu wdrożenia, więc obejmuje nowe pole; jest test |
| I6 uchwyty, limity czasu, P/Invoke | spełniony | 1000 wywołań `FindUnclosable`: liczba uchwytów 432 → 417. Oczekiwania ograniczone do `CloseTimeout` (15 s) i `ExitWait` (10 s); prośba o zamknięcie to `PostMessage`, więc zawieszone okno nie blokuje. Sygnatury przejrzane i użyte w sondach na x64 |
| I7 testy | spełniony, uwaga G3 | 24 testy zamykania powtórzone 6 razy, część przebiegów przy obciążeniu procesora dwukrotnie większą liczbą wątków niż rdzeni: 0 niepowodzeń. CI zielone. Z 12 mutantów 9 zabitych, 3 przeżyły: dwa z G3 i pominięcie `notEnded`, które zwykle dubluje drugie wyszukanie |
| I8 brak danych firmowych, język, atrybucja | spełniony | Grep po diffie i komunikacie commita: bez nazw firmowych, adresów IP i udziałów; trafienia tylko w nazwę pliku `CLAUDE.md`. Kod, komentarze i commit po angielsku, bez atrybucji |

**Dokumentacja:** `README.md` (tabela pól, § Deploying, ostrzeżenie o profilu), `CLAUDE.md` repo, `docs/roadmap.md` i przykładowy profil zgadzają się z kodem, z zastrzeżeniem G1 i G4 („never skipped”).

**Nie sprawdzone na żywo:**

- `installDir` na udziale sieciowym, dysku mapowanym lub podstawionym (`subst`): tylko odczyt kodu. Możliwe, że program uruchomiony przez inną nazwę tego samego serwera nie zostanie rozpoznany.
- Program innego konta: aplikacja nie włącza uprawnienia debugowania, więc nawet uruchomiona jako administrator może dostać odmowę. Wynik to błąd przed zmianami, ale komunikat radzi wtedy uruchomienie jako administrator. To hipoteza, bez dowodu.
- Zamykanie programu z podniesionymi uprawnieniami przez aplikację z podniesionymi uprawnieniami, poza tym, co przechodzi na CI.
- Wygląd okna potwierdzenia: sprawdzone tylko wiązania w XAML i testy modelu widoku.

## Ledger

Codex: not run (brak codex CLI na tym komputerze)

| id | waga | źródło | status | opis |
|---|---|---|---|---|
| G1 | MINOR | bramka | naprawione | proces w trakcie kończenia uznany za zakończony, choć trzyma pliki; nieścisły komentarz `HasEnded` |
| G2 | MINOR | bramka | naprawione (bez testu: wyścigu o pid nie da się wywołać) | po otwarciu pid nie jest potwierdzana nazwa programu |
| G3 | MINOR | bramka | naprawione | brak testów dla „nic nie zamykaj przy odmowie” i dla programu uruchomionego ponownie |
| G4 | MINOR | bramka | naprawione (README) | program uruchomiony przez junction wewnątrz `installDir` pomijany bez słowa; wystarczy opis w README |
| G5 | MINOR | bramka | naprawione | po nieoczekiwanym wyjątku raport podaje zera zamiast liczby zamkniętych programów |

## Poprawki po bramce

- **G1:** proces z kodem wyjścia, ale bez sygnalizacji uchwytu, trafia na listę i jest oczekiwany; brak prawa do zabicia go nie jest wtedy błędem uprawnień. Test `CloseAsync_ProgramThatIsAlreadyEnding_...` był czerwony na starym kodzie w 2 z 3 przebiegów (zależy od wyścigu), po poprawce zielony w 6 z 6.
- **G2:** po otwarciu uchwytów lista po nazwie jest pobierana drugi raz.
- **G3:** dwa nowe testy: odmowa dla jednego programu nie zamyka żadnego, program uruchomiony ponownie jest zgłaszany.
- **G4:** zdanie w `README.md` § Deploying.
- **G5:** błąd drugiego wyszukania wraca w wyniku razem z liczbą zamkniętych programów.
- **Wygląd okna potwierdzenia:** wyrenderowane w motywie jasnym i ciemnym (kopia poza repo), tekst się zawija i mieści.
- **Weryfikacja:** build bez błędów, 1164 testy zielone, 30 pominiętych.

## Wąskie review poprawki (`d22231d`)

Werdykt: bez blokerów, jedna uwaga MINOR (M1, CONFIRMED), naprawiona: kończący się program o tej samej nazwie z innej instalacji był wliczany do zamkniętych, bo Windows nie podaje już jego ścieżki. Nadal jest oczekiwany (do 10 s), ale nie jest liczony; test `CloseAsync_ProgramOfAnotherInstallationIsEnding_IsNotCountedAsClosed`, czerwony na starym kodzie. Gdyby taki proces zawisł przy kończeniu, wdrożenie zakończy się błędem `processNotClosed` przed zmianami w usługach i plikach; zostaje tak celowo, bo jego folderu nie da się ustalić.

## Błąd znaleziony przez CI po scaleniu

Test `CloseAsync_ProgramOfAnotherInstallationIsEnding_IsNotCountedAsClosed` padł raz na CI gałęzi `develop`. Przyczyna w kodzie, nie w teście: program z innego folderu, który zaczął się kończyć między pierwszym a drugim wyszukaniem, był przy drugim uznany za nadal działający (fałszywe `processNotClosed` przed zmianami). Sonda: 5 fałszywych błędów na 237 wywołań przed poprawką, 0 na 230 po niej. Drugie wyszukanie czeka teraz na taki proces (do 10 s) i pomija procesy już zakończone. Bez kolejnego review (limit metody).
