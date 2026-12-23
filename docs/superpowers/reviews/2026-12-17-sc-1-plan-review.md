# SC-1 plan-review, pass 1

- **Zakres:** spec `docs/superpowers/specs/2026-12-16-sc-1-funkcje-konfigurowalne-design.md` + plan `docs/superpowers/plans/2026-12-16-sc-1-funkcje-konfigurowalne.md` @ `5f49275` (`develop`); weryfikacja względem kodu na tym commicie.
- **Codex:** not run (brak codex CLI na tym komputerze).
- **Werdykt:** **APPROVE WITH CHANGES** — 1 BLOCKER, 12 IMPORTANT, 12 MINOR. Struktura planu, kolejność tasków i pokrycie AC są dobre. Mamy jeden bloker (sprzątanie wg manifestu kasuje lokalną konfigurację) i kilka luk w stanach błędu T4 i we współbieżności T2. Wszystko da się zamknąć dopiskami w istniejących taskach, bez przebudowy planu.
- **Sondy uruchomione** (scratch poza repo, usunięty): (a) nazwany mutex + `await` + ponowne zajęcie w tym samym wątku; (b) `File.Move(overwrite)` / `File.Replace` przy otwartym czytelniku; (c) `Path.Combine` / `IsPathFullyQualified` dla wartości `target`; (d) proces potomny bez przekierowania w procesie ze stdio na potokach; (e) zależności pakietu `ModelContextProtocol` 2.4.1 z lokalnego cache NuGet.

## Znaleziska

### P1-01 — BLOCKER — poprawność / utrata danych — T4 (krok 7, manifest), spec §5.3 krok 3 i 6

**Wada.** W specu „nowa lista” to pliki paczki po odjęciu wykluczeń, a sprzątanie usuwa pliki z poprzedniego manifestu, których w niej nie ma. Plik wgrany wcześniej, który użytkownik potem dopisze do `excludeFiles` / `excludeDirs` / `compareFiles`, zostanie więc usunięty z instalacji, choć nadal jest w paczce. Plan nie mówi, względem czego liczy się sprzątanie, ani co trafia do manifestu (np. plik z `compareFiles` skopiowany, bo go brakowało).

**Scenariusz.** Pierwsze wdrożenie App A bez wykluczeń wgrywa `database.properties`, który trafia do manifestu. Użytkownik lokalnie ustawia w nim swoją bazę, a po wpadce dopisuje `excludeFiles: ["database.properties"]`. Przy następnym wdrożeniu plik jest w manifeście, ale nie w „nowej liście”, więc zostaje przeniesiony do kopii zapasowej i znika z instalacji. Po `keepBackups` wdrożeniach znika na dobre. To dokładnie anty-cel ze spec §2.

**Dowód.** spec §5.3: „3. Lista plików = pliki folderu źródła minus `excludeDirs`, `excludeFiles`, `compareFiles`.” oraz „6. … pliki z poprzedniego manifestu nieobecne w nowej liście są przenoszone do kopii zapasowej”. Plan T4 krok 7: „kopia plików i przeniesienie usuniętych do kopii zapasowej”.

**Zmiana.** W T4 (i w specu jako doprecyzowanie):
- kandydaci do sprzątania = poprzedni manifest minus **wszystkie** pliki obecne w paczce (przed wykluczeniami) minus pliki pasujące do bieżących `excludeDirs` / `excludeFiles` / `compareFiles`;
- manifest = wyłącznie pliki skopiowane krokiem nakładki, bez plików z `compareFiles` skopiowanych z powodu braku.

Testy: „plik z manifestu dopisany do `excludeFiles` zostaje nietknięty”, „plik z manifestu dopisany do `compareFiles` zostaje nietknięty”.

### P1-02 — IMPORTANT — maszyna stanów — T4 (kroki 6, 10, 13), spec §5.3 krok 9 i 12, AC4

**Wada.** Po nieudanym `postDeploy` naturalnym ruchem jest ponowne wdrożenie: nie jest pomijane, bo tożsamość nie została zapisana. Ponowne wdrożenie robi nową kopię zapasową z plików, które już są nową wersją. Do tego retencja działa tylko po sukcesie i liczy kopie, nie wersje.

**Scenariusz.** v1 wdrożone. Wdrożenie v2: kopia B1 (pliki v1), `postDeploy` pada. Ponowienie: kopia B2 (pliki v2), znowu pada. Trzecie ponowienie się udaje: kopia B3 (pliki v2), retencja przy `keepBackups: 2` usuwa B1. „Przywróć” odtwarza v2 z B3, a stan pokazuje v1, bo w B3 „poprzednia tożsamość” to wciąż v1. Wersji v1 nie da się już przywrócić.

**Dowód.** spec §5.3 krok 9: „tożsamość NIE jest zapisana jako wdrożona (ponowne wdrożenie nie zostanie pominięte), kopia zapasowa dostępna do przywrócenia”. Plan T4 krok 6 tworzy kopię przy każdym przebiegu.

**Zmiana.** Do niezmienników T4: gdy stan ma kopię „oczekującą” (zrobioną przez przebieg zakończony porażką `postDeploy`) dla tej samej tożsamości źródła, ponowne wdrożenie jej używa zamiast tworzyć nową. Retencja nigdy nie usuwa najnowszej kopii z tożsamością różną od bieżąco wdrożonej. Test: „`postDeploy` pada, ponowienie kończy się sukcesem, przywrócenie wraca do v1, a stan wskazuje v1”.

### P1-03 — IMPORTANT — spójność po awarii — T4 (kroki 6–9), T5 (czas życia hosta)

**Wada.** Kopia zapasowa trafia do stanu dopiero w kroku 9, a pliki instalacji zmieniają się już w kroku 7. Jeśli proces zginie między 7 a 9, „Przywróć” nie zobaczy właściwej kopii: odtworzy starszą albo zgłosi „brak kopii”. Proces `--mcp` może zginąć właśnie w tym oknie: klient MCP zamyka stdin (koniec sesji Claude Code), host się wyłącza i kończy proces w połowie kopiowania. Plan nie mówi, że wyłączenie hosta czeka na trwającą operację.

**Scenariusz.** `deploy` przez MCP, w połowie kroku 7 użytkownik zamyka Claude Code. Usługi zostają zatrzymane, instalacja jest w połowie v1, w połowie v2, a stan wskazuje kopię z poprzedniego wdrożenia (v0→v1). „Przywróć” odtwarza pliki v0 na mieszaną instalację.

**Dowód.** Plan T4: „9. zapis manifestu i kopii w stanie” po „7. kopia plików”. Plan T4 mówi też: „anulowanie po zatrzymaniu usług nie przerywa kroków 6–13 w połowie”, ale nic o zakończeniu procesu.

**Zmiana.**
- T4: kopia rejestrowana w stanie jako `pending` przed pierwszym zapisem do instalacji (koniec kroku 6); przywrócenie bierze najnowszą kopię, także `pending`.
- T5: przy wyłączeniu hosta nowe wywołania są odrzucane, a trwająca operacja kończy się przed wyjściem (`ShutdownTimeout` ≥ najgorszy czas operacji, albo jawne oczekiwanie).
- Test: „proces zabity po części kroku 7, przywrócenie odtwarza stan sprzed wdrożenia”.

### P1-04 — IMPORTANT — brakujące stany błędu — T4 (kroki 6–8), spec §5.3 krok 6

**Wada.** Plan nie opisuje trzech sytuacji:
- nieudana kopia zapasowa w kroku 6 (brak miejsca w `packagesRoot`, długa ścieżka);
- nieudane automatyczne cofnięcie (ten sam zablokowany plik, brak miejsca);
- błąd w kroku 8 (`compareFiles`: kopia brakującego pliku).

Zbiór statusów nie ma stanu „cofnięcie nieudane”. Implementer zwróci `RolledBack` albo wyjątek, a instalacja zostanie niespójna. Kopia może przy tym zostać później usunięta przez retencję.

**Scenariusz.** Kopia pliku nr 40 pada (zablokowany). Cofanie pada na pliku nr 12, bo antywirus trzyma go otwartego. Raport mówi `RolledBack`, usługi startują na mieszanych binariach.

**Dowód.** Plan T4 krok 7: „błąd → przywrócenie z kopii, start usług, `RolledBack`”. Kroki 6 i 8 nie mają ścieżki błędu.

**Zmiana.** Dopisać do T4:
- błąd kopii zapasowej → usunięcie częściowej kopii, start usług, `Failed` „bez zmian”;
- błąd cofnięcia → `Failed` z listą nieodtworzonych plików, usługi zostają zatrzymane, kopia oznaczona jako nienaruszalna (poza retencją), stan oznacza wdrożenie jako niespójne;
- błąd w kroku 8 traktowany jak błąd kroku 7.

Testy: po jednym na każdą z tych ścieżek.

### P1-05 — IMPORTANT — kompletność kopii zapasowej — T4 (kroki 6, 8), AC4

**Wada.** Lista „dodanych” w kopii zapasowej powstaje przed kopiowaniem z listy nakładki. Plik z `compareFiles` skopiowany w kroku 8, bo go brakowało, nie trafia na nią. Po „Przywróć” zostaje w instalacji, więc instalacja nie wraca do stanu sprzed wdrożenia (AC4).

**Dowód.** Plan T4 krok 6: „kopia zapasowa (nadpisywane, lista dodanych, do usunięcia wg manifestu …)”; krok 8: „brak w instalacji → kopia”.

**Zmiana.** W kroku 6 lista dodanych obejmuje także pliki `compareFiles`, które zostaną skopiowane. Test: „przywrócenie usuwa plik porównywany skopiowany przy wdrożeniu”.

### P1-06 — IMPORTANT — współbieżność — T2 (blokada)

**Wada.** Plan podsuwa „nazwany mutex z obsługą porzucenia”. Mutex ma powinowactwo do wątku, a operacje są asynchroniczne: zwolnienie po `await` na innym wątku rzuca wyjątek, więc blokada zostaje zajęta do końca procesu. Mutex jest też rekurencyjny w obrębie wątku, a T2 wymaga „zajęte” przy drugiej próbie w tym samym procesie. Hipoteza (niesprawdzona): GUI uruchomione jako administrator (repo `CLAUDE.md`: „Application requires administrator privileges to start/stop services”) tworzy obiekt z etykietą High, a nieuprzywilejowany `--mcp` dostaje odmowę dostępu zamiast „zajęte”.

**Dowód (sonda a):**
```
second WaitOne(0) same thread: True
release after await: ApplicationException: Object synchronization method was called from an unsynchronized block of code.
```

**Zmiana.** W T2 usunąć sugestię mutexu i wskazać plik blokady otwarty z `FileShare.None` (zwalniany przez system przy śmierci procesu), z wewnątrzprocesowym rejestrem zajętych zakresów. Testy: „zwolnienie po `await` na innym wątku”, „GUI z podniesionymi uprawnieniami + `--mcp` bez nich → zajęte / wolne, bez wyjątku” (ten drugi ręcznie w odbiorze, jeśli CI nie da rady).

### P1-07 — IMPORTANT — kompozycja blokad — T4 („Aktualizuj”), spec §5.5–5.6

**Wada.** „Aktualizuj” = pobranie (blokada `source:<from>`) + wdrożenie (blokady `deployment:<nazwa>` i `source:<from>`). Blokada z T2 nie czeka i ma dawać „zajęte” także w tym samym procesie. Plan nie mówi, kto trzyma którą blokadę w czasie „Aktualizuj”. Naiwna implementacja zajmuje obie blokady, woła pobieranie i dostaje od siebie samej „operacja w toku”. Alternatywa (pobierz, zwolnij, wdróż) otwiera okno, w którym inny proces podmienia folder źródła albo zajmuje wdrożenie.

**Dowód.** Plan T2: „druga próba zajęcia tego samego zakresu w tym samym i w drugim procesie dostaje „zajęte””. Plan T4: „aktualizuj (nazwa, `force`, postęp) → raport łączny” — bez opisu blokad.

**Zmiana.** W T4: „Aktualizuj” zajmuje `deployment:` i `source:` raz, na całość. Pobieranie z T3 ma wariant wołany pod już trzymaną blokadą (przekazany uchwyt). Test: „Aktualizuj z nową paczką nie zgłasza „operacja w toku”, a równoległe pobranie tego źródła z drugiego procesu tak”.

### P1-08 — IMPORTANT — współbieżność plików — T2 (stan), T1 (`profile-cache.json`), T4 (kroki 9 i 13)

**Wada.** Zapis „do pliku tymczasowego i podmiana” pada, gdy inny proces trzyma plik otwarty do odczytu, a odczyt stanu w planie nie jest pod blokadą. GUI czyta stan cyklicznie (wersje w zakładce), MCP przy każdym `get_status`. Plan nie mówi też, co się dzieje, gdy zapis stanu padnie po zmianie instalacji (krok 9 / 13): wyjątek w środku maszyny stanów. `profile-cache.json` zapisują oba procesy (MCP przy każdym wywołaniu), a plan nie wymaga zapisu atomowego ani nie mówi, że uszkodzona kopia znaczy „brak kopii”.

**Dowód (sonda b):** podmiana przy otwartym `File.OpenRead`:
```
Move over open reader: UnauthorizedAccessException: Access to the path is denied.
Replace over open reader: IOException: The process cannot access the file because it is being used by another process.
```

**Zmiana.**
- T2: odczyt stanu pod tą samą blokadą pliku (albo `FileShare.ReadWrite | FileShare.Delete` i ponowienia zapisu z limitem); nieudany zapis stanu po zmianie instalacji daje `Warning` z kodem „stan niezapisany”, nie wyjątek.
- T1: kopia podręczna zapisywana atomowo; uszkodzona albo nieczytelna = brak kopii.
- Testy: „zapis stanu przy równoległym czytelniku z drugiego procesu”, „uszkodzona kopia podręczna przy niedostępnym profilu → `Unavailable`”.

### P1-09 — IMPORTANT — bezpieczeństwo ścieżek — T1 (walidator `target`), T3 (podmiana)

**Wada.** Reguła „`target` absolutny / z `..`” nie łapie ścieżek zakorzenionych, ale nie w pełni kwalifikowanych (`\AppA`, `C:AppA`). Z nimi `Path.Combine` ucieka z folderu roboczego, a T3 usuwa i podmienia katalog poza nim. Plan nie wymaga też, żeby `target` był unikalny i niezagnieżdżony w połączonej liście. Dwa źródła z tym samym `target` (albo `AppB` i `AppB\cfg`) nadpisują sobie nawzajem wynik, a wdrożenie wgrywa pliki innego źródła.

**Dowód (sonda c):**
```
\AppA   fullyQualified=False rooted=True  combine=\AppA  full=C:\AppA
C:AppA  fullyQualified=False rooted=True  combine=C:AppA full=<katalog bieżący procesu>\AppA
```

**Zmiana.**
- T1: `target` odrzucany, gdy `Path.IsPathRooted`, gdy zawiera segment `..` (oba separatory `\` i `/`) albo gdy pełna ścieżka po `GetFullPath` nie leży ściśle pod `packagesRoot`;
- po połączeniu: `target` bez wielkości liter unikalny i niezagnieżdżony w innym (problem dla obu wpisów);
- T3: ta sama kontrola zawierania tuż przed podmianą.

Testy: po jednym na każdy przypadek.

### P1-10 — IMPORTANT — bezpieczeństwo ścieżek — T4 (`_backups\<wdrożenie>`, retencja), T1 (walidacja `name`)

**Wada.** `name` wdrożenia to dowolny tekst, a plan używa go wprost jako segmentu ścieżki kopii zapasowych. Retencja „usuwa najstarsze” katalogi w `_backups\<name>`. Nazwa `..` (albo z `\`, `:`, `/`) wskazuje inny katalog i retencja kasuje tam podkatalogi, np. pobrane paczki w `packagesRoot`. Nazwy ze znakami niedozwolonymi dają wyjątek w połowie operacji.

**Dowód.** Plan T4: „kopia zapasowa w `packagesRoot\_backups\<wdrożenie>\<czas>`”; spec §4.3 dla `name` wymaga tylko unikalności.

**Zmiana.**
- T4: segment katalogu kopii wyprowadzony z nazwy (oczyszczenie i skrót), z kontrolą zawierania pod `_backups`;
- retencja usuwa wyłącznie katalogi o formacie znacznika czasu;
- T1: albo odrzuca nazwy niebędące poprawnym pojedynczym segmentem.

Test: „wdrożenie o nazwie `..` nie tworzy ani nie usuwa niczego poza `_backups`”.

### P1-11 — IMPORTANT — czystość stdio MCP — T4 (abstrakcja procesów), T5

**Wada.** Proces potomny uruchomiony bez przekierowania dziedziczy uchwyty std rodzica. W trybie `--mcp` to potoki protokołu. Plan wymaga przechwycenia wyjścia tylko dla `postDeploy` i nie mówi nic o stdin. Komenda, która czyta wejście („press any key”, pytanie o potwierdzenie), zje bajty JSON-RPC klienta albo zawiśnie do limitu czasu. Każde przyszłe uruchomienie procesu bez przekierowania stdout zepsuje protokół.

**Dowód (sonda d):** rodzic ze stdout na potoku uruchomił `cmd /c echo …` bez przekierowań, a na stdout rodzica pojawiło się `CHILD-BYTES-ON-PARENT-STDOUT`. Dziedziczenie stdin wskazuje ta sama sonda (stdin rodzica pusty po potomku), ale z zastrzeżeniem: host `dotnet run` mógł zaburzyć wynik.

**Zmiana.** Niezmiennik w T4/T5: każdy proces potomny ma przekierowane stdin (zamknięte zaraz po starcie), stdout i stderr. Test integracyjny T5: `postDeploy`, który pisze na stdout i czyta stdin, przy czym stdout sesji MCP zostaje czysty, a następne żądanie klienta jest obsłużone.

### P1-12 — IMPORTANT — rozmiar i review — T3 (oraz walidator w T1)

**Wada.** T3 ma `size: M`, choć zawiera granicę bezpieczeństwa (zip-slip, ucieczka `target`) i atomową podmianę katalogu. Na tym komputerze M bez Codexa nie ma review per task i trafia do bramki jako nierecenzowany. Definicja L obejmuje „auth i bezpieczeństwo”.

**Dowód.** Plan T3: „**size:** M (silnik plikowy w jednej warstwie; blokady i stan z T2)”; metoda: „M … Codex `task` …, `not run` → do bramki jako nierecenzowany”.

**Zmiana.** T3 → `size: L` (bezpieczeństwo: archiwa i ścieżki), albo `review: claude` z tym powodem. Walidację `target` z P1-09 objąć tym samym review.

### P1-13 — IMPORTANT — wymaganie bez taska — T5, spec §4.1 i §5.7

**Wada.** Spec każe zapisywać w dzienniku operacji także akcje MCP. T5 nie wspomina o dzienniku, a `start_service` / `stop_service` nie są operacjami T3/T4 i nie dają raportu, który T2 dopisze.

**Dowód.** spec §4.1: „dziennik operacji (pobrania, wdrożenia, przywrócenia, akcje MCP)”.

**Zmiana.** T5: każde wywołanie narzędzia (nazwa, argumenty, wynik) dopisywane przez dziennik z T2. Test: „`stop_service` przez MCP zostawia wpis w `logs\operations-<data>.log`”.

### P1-14 — MINOR — porównanie tożsamości — T3/T4, spec §4.6, AC5

Brak tożsamości (`wholeFolder` albo stan po uszkodzeniu) musi znaczyć „różne”, nigdy „równe”. Implementacja porównująca `null == null` zwróci `NoChange` dla każdego wdrożenia z `wholeFolder` i po uszkodzonym stanie. Test uszkodzonego stanu w T4 łapie drugi przypadek, pierwszego nic. Dopisać niezmiennik i test: „wdrożenie ze źródła `wholeFolder` nigdy nie jest pomijane”. W README odnotować, że „Aktualizuj” na takim źródle zawsze zatrzymuje usługi.

### P1-15 — MINOR — nazwa exe — T5, scenariusze

Plan i środowisko E2E mówią „`ServicesChecker.UI.exe --mcp`”, a projekt UI ma `<AssemblyName>ServicesChecker</AssemblyName>` (`src/ServicesChecker.UI/ServicesChecker.UI.csproj`), więc exe to `ServicesChecker.exe`. Poprawić nazwę w T5 i w sekcji scenariuszy.

### P1-16 — MINOR — wyścig w autoaktualizacji — T8

Między sprawdzeniem procesów a `robocopy` klient MCP może uruchomić `--mcp`. Skrypt woła `robocopy … /E /XF …` bez `/R` i `/W`, więc przy zablokowanym exe robocopy ponawia z domyślnymi parametrami (bardzo długo), a aplikacja nie wraca. Dowód: `GitHubUpdateService.cs` w `ApplyUpdateAndRestart` — `robocopy "{stagingPath}" "{appDir}" /E /XF {protectedFilesExclusion}`. Zmiana w T8: skrypt ponownie sprawdza procesy tego exe tuż przed kopią, a `robocopy` dostaje krótkie `/R:` i `/W:`. Test kontraktowy obejmuje obie rzeczy.

### P1-17 — MINOR — ścieżki względne — T1/T7, spec §4.2

Spec wymaga `packagesRoot` absolutnego, ale plan nie waliduje tego ani przy zapisie (T7), ani przy odczycie (T1/T3). Proces `--mcp` ma inny katalog bieżący niż GUI (uruchamia go Claude Code), więc ścieżka względna daje dwa różne foldery robocze. To samo dotyczy `profilePath`. Dodać walidację (odrzucenie z komunikatem) i test.

### P1-18 — MINOR — kompletność walidatora — T1, spec §4.3–4.4

Lista „niepoprawny wpis” w T1 pomija: `keepBackups ≥ 1`, absolutny `postDeploy.command`, `inner` tylko z `newestFolder`, dodatnie limity czasu, `stopServices` jako niepuste nazwy. Nie mówi też, co znaczy brak `schemaVersion` w profilu. Dopisać te reguły do niezmienników i testów T1.

### P1-19 — MINOR — dziennik z dwóch procesów — T2

GUI i `--mcp` dopisują do tego samego `operations-<data>.log`. Domyślne dopisywanie otwiera plik bez współdzielenia zapisu, więc drugi proces dostaje błąd, który T2 połyka, i wpis przepada. Dopisać: otwarcie z `FileShare.ReadWrite` i krótkie ponowienie (albo zapis pod blokadą pliku dziennika). Test: „dwa procesy dopisują równolegle, oba wpisy są w pliku”.

### P1-20 — MINOR — test limitu czasu udziału a zakaz danych — T1

Test „limit czasu udziału kończy się `Unavailable`” kusi, żeby użyć nieosiągalnego hosta albo adresu IP, a w repo adresów IP być nie może. Doprecyzować: czytnik profilu za abstrakcją, w teście wstrzyknięte opóźnienie. Odczyt otoczony `Task.Run` + `WaitAsync`, bo anulowanie `ReadAllTextAsync` nie przerywa otwarcia pliku na SMB.

### P1-21 — MINOR — serializacja enumów — T1, spec §4.2

Spec pisze `dockerMode` małymi literami (`"auto"`). Istniejące `theme` jest dziś zapisywane liczbą (`JsonSettingsRepository` nie ma konwertera enumów). Globalny konwerter tekstowy zmieni format `theme`. Doprecyzować: konwerter z polityką camelCase tylko dla nowych enumów (albo dla wszystkich, z testem, że stary numeryczny `theme` nadal się wczytuje), odczyt bez wielkości liter.

### P1-22 — MINOR — „czy dostępna nowsza” niezdefiniowane — T5/T6, spec §5.8–5.9

Nie wiadomo, czy wskaźnik porównuje pobraną tożsamość z wdrożoną (lokalnie), czy pyta udział. Drugie oznacza dostęp do UNC przy każdym `get_status` i odświeżeniu zakładki. Zdefiniować jako „pobrana ≠ wdrożona”, bez dostępu do udziału.

### P1-23 — MINOR — spójność planu — T2, T6, T7, T8, T9, scenariusze

- T8 zakłada plik `.resx` (idzie przed T6), a T6 wciąż wymienia „infrastruktura zasobów `.resx`” w plikach. T7 korzysta z zasobów, ale nie deklaruje zależności od T8.
- T6 i T8 zmieniają `MainWindowViewModel.cs`.
- T2 wymaga „pomocniczego procesu testowego”, ale nie wymienia projektu pomocnika w plikach (musi trafić do `ServicesChecker.sln`).
- T9 (`size: S`) obejmuje 4 pliki + test.
- S27 nie sprawdza części AC6 „po zakończeniu pierwszej druga może ruszyć”.
- T5: podniesienie `Microsoft.Extensions.*` do 10.x jest konieczne, nie warunkowe: `ModelContextProtocol` 2.4.1 zależy od `Microsoft.Extensions.Hosting.Abstractions` i `Logging.Abstractions` 10.0.14 (sonda e), a repo ma `Microsoft.Extensions.DependencyInjection` 9.0.1.

### P1-24 — MINOR — luka w specu (do decyzji planisty) — spec §4.6, T3

Tożsamość `newestFolder` bez `inner` = nazwa folderu + czas utworzenia. Folder, który build jeszcze zapisuje, zostanie pobrany częściowo i oznaczony jako „aktualne”, a kolejne pobranie niczego nie poprawi. Rozważyć dodanie do tożsamości łącznego rozmiaru i liczby plików albo minimalnego wieku folderu.

### P1-25 — MINOR — luka w specu (do decyzji planisty) — spec §5.3, §5.8, T4/T5

Dwa podobne przypadki:
- **Korzeń paczki.** Archiwum z jednym katalogiem najwyższego poziomu (częste przy buildach) daje korzeń paczki o poziom wyżej niż pliki. Przy `excludeDirs: ["*"]` wdrożenie niczego nie kopiuje i kończy się `Success`. Wystarczy reguła (np. „pusty zbiór plików do wdrożenia = `Failed`”) albo pole na podkatalog korzenia.
- **Sterowanie usługą w trakcie wdrożenia.** `start_service` / `stop_service` z MCP (i z zakładki Services) nie respektują blokady wdrożenia. Usługę można uruchomić w trakcie kopiowania. Rozważyć odmowę „operacja w toku”, gdy usługa należy do `stopServices` wdrożenia z zajętą blokadą.

## Review Focus (z planu)

1. **Wdrożenie i cofanie (T4):** sprawdzone. Kolejność kroków zgodna ze spec. Luki: P1-01 (BLOCKER), P1-02, P1-03, P1-04, P1-05, P1-10, P1-14, P1-25.
2. **Blokady i stan między procesami (T2):** sprawdzone sondami a i b. Znaleziska: P1-06, P1-07, P1-08, P1-19.
3. **Serwer MCP (T5):** sprawdzone. Allowlista nazw i brak narzędzi ze ścieżką lub komendą są w planie poprawne; logowanie hosta na stderr i test na zbudowanym exe są. Znaleziska: P1-11 (stdio procesów potomnych), P1-03 (czas życia hosta), P1-13, P1-15. Wykonalność: `ModelContextProtocol` 2.4.1 istnieje (net8/9/10, netstandard2.0), wymaga `Microsoft.Extensions.*` 10.x (P1-23). Stdio w procesie WinExe nie było sondowane. Plan wymaga na to testu integracyjnego na zbudowanym exe, co uznaję za wystarczające.
4. **Profil (T1):** sprawdzone. Pierwszeństwo zmiennej, łączenie z pochodzeniem, nienadpisywanie kopii i stary `settings.json` mają testy. Znaleziska: P1-08 (zapis kopii z dwóch procesów), P1-17, P1-18, P1-20, P1-21.
5. **Pobieranie (T3):** sprawdzone. Staging, podmiana z powrotem starego i odrzucenie całego archiwum są w planie. Znaleziska: P1-09 (ucieczka `target`, kolizje), P1-12 (rozmiar), P1-14, P1-24.
6. **Autoaktualizacja (T8):** sprawdzone na `GitHubUpdateService.cs` (lista chroniona, skrypt `robocopy /E /XF`). Wykluczenia z jednej listy i wykrycie procesu z nieczytelną ścieżką są w planie poprawne. Znalezisko: P1-16.

## Pokrycie briefu

| Punkt | Stan | Jak / gdzie |
|---|---|---|
| 1. Spec ↔ plan | sprawdzone | §2 zakres 1–10, §4.1–4.6, §5.1–5.12, AC1–AC12 z każdym „co gdy” zestawione z T1–T9 i S1–S34. Wszystkie „co gdy” mają wiersz scenariusza (AC3: S15–S24, część łączona). Wyjątki: P1-13 (akcje MCP w dzienniku), P1-23 (S27 bez drugiej połowy AC6). |
| 2. Interfejsy i kolejność | sprawdzone | Dla kolejności T1→T2→T8→T3→T4→T7→T6→T5→T9 każdy konsument dostaje kontrakt od taska wcześniejszego. Zależności nie w pełni zadeklarowane: T7→T8 (P1-23). Kontrakty: stałe nazw (T1→T8), stan i blokady (T2→T3/T4/T5), raport (T2→T5/T6). |
| 3. Ryzyka poprawności | sprawdzone | Sondy a–d. Znaleziska P1-01…P1-11, P1-14, P1-16, P1-19. |
| 4. Rozmiary, review, scenariusze, wizualna | sprawdzone | T2/T4/T5 = L zasadnie. T3 niedoszacowany (P1-12), T9 (P1-23). 9 tasków, 36 KB (< 15 / 40 KB). Tabela ekranów obejmuje Packages, Configuration, Services, Statistics i okno główne w dwóch motywach. |
| 5. Dane organizacji | sprawdzone | grep spec, planu i `docs/roadmap.md` listą nazw z `CLAUDE.md` projektu oraz wzorcem adresu IP: 0 trafień. Jedyne udziały to `\\server\…` (ogólne). |
| 6. Wykonalność stosu | częściowo | MCP SDK 2.4.1 i zależności: sprawdzone (cache NuGet). Single-file bez trimmingu z refleksyjną rejestracją narzędzi: zgodne z `release.yml` (`PublishTrimmed=false`). Stdio w WinExe: nie sondowane, pokryte testem T5. Uprawnienia między GUI podniesionym a `--mcp`: hipoteza w P1-06, nie sprawdzone. |
| Szablon planu v3 | sprawdzone | Brak kodu i kotwic `plik:linia` (grep: 0). Każdy task ma `size:`. Jest linia „Końcówka wg metody”. Projekt szczegółowy tylko w T4 (maszyna stanów). |

## Ledger

Triage planisty 2026-12-17. Źródło: Claude (`reviewer`); `Codex: not run (brak codex CLI na tym komputerze)`. Każde znalezisko sprawdzone na tekście speca i planu @ `5f49275`, twierdzenia o kodzie grepem, twierdzenia o platformie sondami reviewera (a–e). Pass 2: nie (1 BLOCKER, próg pass 2 `reviewer` to 3; Codex pass 2 not run).

| ID | Źródło | Waga | Werdykt | Akcja | Dowód |
|---|---|---|---|---|---|
| P1-01 | Claude | BLOCKER | CONFIRMED | spec §5.3 kr. 6 + T4 kr. 6–7: sprzątanie = manifest minus wszystkie pliki paczki minus bieżące wykluczenia i `compareFiles`; manifest = pliki z kroku nakładki; S35 | spec §5.3 kr. 3 i 6 (nowa lista po wykluczeniach) |
| P1-02 | Claude | IMPORTANT | CONFIRMED | spec §4.6, §5.3 kr. 5, §5.4 + T4: tożsamość instalacji z informacją o sukcesie; ponowienie tej samej paczki po błędzie `postDeploy` używa najnowszej kopii; przywrócenie ustawia udanie wdrożoną tylko po sukcesie; S38 | spec §5.3 kr. 9 i 12; plan T4 kr. 6 |
| P1-03 | Claude | IMPORTANT | CONFIRMED | kopia rejestrowana jako `oczekująca` przed pierwszym zapisem; wdrożenie odmawia przy `oczekującej`; T5: zamknięcie stdin kończy trwającą operację; S37, S40 | plan T4 kr. 9 po kr. 7 |
| P1-04 | Claude | IMPORTANT | CONFIRMED | spec §5.3 kr. 5–6 + T4 kr. 6–7: błąd kopii, nieudane cofnięcie (usługi zatrzymane, kopia `oczekująca`), błąd kr. 8 jak kr. 7; S36 | plan T4 kr. 6 i 8 bez ścieżki błędu |
| P1-05 | Claude | IMPORTANT | CONFIRMED | lista dodanych obejmuje porównywane skopiowane z braku (spec §5.3 kr. 5, AC4); S39 | plan T4 kr. 6 vs kr. 8 |
| P1-06 | Claude | IMPORTANT | CONFIRMED | T2: plik blokady `FileShare.None` w `locks`, bez mutexu; spec §8 poprawiony; test `await`; wiersz odbioru GUI admin + `--mcp` | sonda a (`ApplicationException`, rekurencja) |
| P1-07 | Claude | IMPORTANT | CONFIRMED | spec §5.5 + T2/T3/T4: „Aktualizuj” trzyma obie blokady na całość, pobieranie w wariancie pod trzymaną blokadą; test | plan T2 „nigdy nie czeka”, T4 bez opisu |
| P1-08 | Claude | IMPORTANT | CONFIRMED | T2: odczyt i zapis stanu pod krótką blokadą, „stan niezapisany” zamiast wyjątku; T1: atomowa kopia podręczna, uszkodzona = brak; T4 kr. 9; testy | sonda b (`UnauthorizedAccessException` / `IOException`) |
| P1-09 | Claude | IMPORTANT | CONFIRMED | spec §4.3 + T1: `target` niezakorzeniony, pod folderem roboczym, unikalny i niezagnieżdżony; T3: kontrola przed podmianą; testy | sonda c (`\AppA`, `C:AppA`) |
| P1-10 | Claude | IMPORTANT | CONFIRMED | spec §5.3 kr. 5 + T4: segment kopii z oczyszczonej nazwy i skrótu, kontrola zawierania, retencja tylko katalogów znacznika czasu; test `..` | plan T4 `_backups\<wdrożenie>`; spec §4.3 `name` tylko unikalne |
| P1-11 | Claude | IMPORTANT | CONFIRMED | spec §5.8 + T4/T5: procesy potomne z przekierowanym stdin/stdout/stderr; test integracyjny na exe; S40 | sonda d |
| P1-12 | Claude | IMPORTANT | CONFIRMED | T3 `size: L` (review `reviewer`, bo Codex not run) | definicja L: bezpieczeństwo |
| P1-13 | Claude | IMPORTANT | CONFIRMED | spec §5.8 + T5: każde wywołanie narzędzia w dzienniku; test | spec §4.1 „akcje MCP”; T5 bez dziennika |
| P1-14 | Claude | MINOR | CONFIRMED | spec §4.6 + T3/T4: brak tożsamości = różne; test `wholeFolder`; uwaga w README (T9) | spec §4.6 vs plan T4 kr. 3 |
| P1-15 | Claude | MINOR | CONFIRMED | T5 i środowisko E2E: `ServicesChecker.exe` | `ServicesChecker.UI.csproj`: `<AssemblyName>ServicesChecker</AssemblyName>` |
| P1-16 | Claude | MINOR | CONFIRMED | T8: ponowne sprawdzenie procesów przed `robocopy`, `/R:` `/W:`; test kontraktowy | `GitHubUpdateService.cs`: `robocopy … /E /XF …` bez `/R` `/W` |
| P1-17 | Claude | MINOR | CONFIRMED | spec §4.2 + T1/T7: `profilePath` i `packagesRoot` względne odrzucone; testy | spec §4.2 bez reguły dla `profilePath`, plan bez walidacji |
| P1-18 | Claude | MINOR | CONFIRMED | spec §4.3–4.4 + T1: komplet reguł walidatora, brak `schemaVersion` = 1 | plan T1 lista niepełna |
| P1-19 | Claude | MINOR | CONFIRMED | T2: dziennik z `FileShare.ReadWrite` i ponowieniem; test dwóch procesów | `File.AppendAllText` otwiera z `FileShare.Read` |
| P1-20 | Claude | MINOR | CONFIRMED | T1: czytnik profilu za abstrakcją, `Task.Run` + `WaitAsync`, test z wstrzykniętym opóźnieniem | zakaz adresów IP w repo |
| P1-21 | Claude | MINOR | CONFIRMED | T1: nowe enumy tekstem camelCase, liczbowy `theme` dalej czytany; test | `JsonSettingsRepository.cs`: tylko `PropertyNamingPolicy`, bez konwertera enumów |
| P1-22 | Claude | MINOR | CONFIRMED | spec §5.8 + T6: „nowsza” = pobrana ≠ udanie wdrożona, ze stanu | spec §5.8 bez definicji |
| P1-23 | Claude | MINOR | CONFIRMED | T6/T7 zależą od T8 (zasoby); T6 rozszerza plik z T8; `tests/ServicesChecker.TestHelper` w T2; T9 `size: M`; S27 uzupełniony; T5 podniesienie `Microsoft.Extensions.*` wymagane | sonda e (nuspec `Logging.Abstractions` 10.0.14); `Directory.Packages.props` 9.0.1 |
| P1-24 | Claude | MINOR | CONFIRMED | spec §4.6 + T3: tożsamość `newestFolder` bez `inner` z liczbą plików i łącznym rozmiarem; test | spec §4.6 (nazwa + czas utworzenia) |
| P1-25 | Claude | MINOR | CONFIRMED | spec §5.3 kr. 3: pusta lista = błąd przed usługami; spec §5.8 + T5: `start_service`/`stop_service` usługi wdrożenia w toku → „operacja w toku”; testy | spec §5.3 kr. 3, §5.8 |

Plan po łatce: 9 tasków, ok. 42 KB (cel szablonu 40 KB). Nie dzielony: łatka dodaje wyłącznie niezmienniki i testy dla znalezisk, a lista testów T4 odsyła do wierszy scenariuszy zamiast je powtarzać.
