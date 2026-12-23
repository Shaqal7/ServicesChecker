# Plan SC-1: pobieranie paczek, wdrożenia, profil konfiguracji i serwer MCP

## Nagłówek

- **Cel:** aplikacja wczytuje profil zespołu i łączy go z konfiguracją lokalną; pobiera paczki ze źródeł do folderu roboczego, wdraża je kopią nakładkową z kopią zapasową, przywróceniem i sprawdzeniem po starcie; udostępnia to wszystko w nowej zakładce „Packages” i przez serwer MCP `ServicesChecker.exe --mcp`; Docker staje się opcjonalny; autoaktualizacja chroni nowe pliki; `develop` dostaje CI.
- **Linki:** spec `docs/superpowers/specs/2026-12-16-sc-1-funkcje-konfigurowalne-design.md` (sekcje cytowane jako „spec §n”, kryteria jako AC1–AC12); roadmapa `docs/roadmap.md` (wiersz SC-1); raport plan-review `docs/superpowers/reviews/2026-12-17-sc-1-plan-review.md` (pass 1: APPROVE WITH CHANGES, 1 BLOCKER / 12 IMPORTANT / 12 MINOR, wszystkie CONFIRMED i wprowadzone do speca i planu; Codex not run).
- **Warunek startu:** gałąź `develop` z commitem tego planu; .NET 10 SDK na Windows; testy na `develop` zielone przed pierwszym taskiem (stan bazowy zapisany w postępie fazy).
- **Repo i gałąź:** `github.com/Shaqal7/ServicesChecker`; integracyjna `develop`; pracy `feat/sc-1-funkcje-konfigurowalne`.
- **Twarde ograniczenie:** żadnych danych konkretnej organizacji w kodzie, testach, przykładach, dokumentacji i komunikatach commitów (spec, zasada nadrzędna). Przykłady: `App A`, `\\server\builds\appA`, `D:\Apps\AppA`, `http://localhost:5000/live`.
- **Końcówka wg metody (`~/.claude/CLAUDE.md`).**

## Review Focus

1. **Wdrożenie i cofanie (T4):** każda ścieżka błędu z spec §5.3 kończy się w stanie opisanym w AC3 (pliki, usługi, stan, kopia). Patrz na kolejność: walidacja przed zatrzymaniem usług, kopia zapasowa przed pierwszym zapisem, zapis manifestu dopiero po kopii, tożsamość dopiero po pełnym sukcesie, usługi zostają zatrzymane tylko po nieudanym `postDeploy`.
2. **Blokady i stan między procesami (T2):** GUI i `--mcp` działają równolegle; utracona aktualizacja `deploy-state.json` albo blokada niezwolniona po wyjątku to realne błędy. Patrz na zakres blokad (źródło + wdrożenie), na odczyt-modyfikację-zapis stanu pod blokadą pliku i na zachowanie po zabitym procesie.
3. **Serwer MCP (T5):** jedyny bajt na stdout spoza protokołu psuje sesję klienta; argumenty narzędzi to wyłącznie nazwy z połączonej konfiguracji (allowlista); brak narzędzia przyjmującego ścieżkę albo komendę.
4. **Profil (T1):** pierwszeństwo zmiennej nad polem, łączenie po kluczu z pochodzeniem, kopia podręczna nigdy nienadpisana złym profilem, stary `settings.json` czytany bez utraty danych.
5. **Pobieranie (T3):** poprzedni wynik nietknięty przy każdym błędzie i anulowaniu; archiwum z wpisem wychodzącym poza katalog odrzucone; `target` nie ucieka z folderu roboczego.
6. **Autoaktualizacja (T8):** każda nazwa z listy plików chronionych trafia do wykluczeń skryptu; wykrycie procesu `--mcp` działa także, gdy proces jest niedostępny do odczytu (inne uprawnienia).

## Taski

Kolejność wykonania W1: T1 → T2 → T8 → T3 → T4 → T7 → T6 → T5 → T9.

### T1. Model konfiguracji, profil i łączenie

- **size:** M (zmiana kontraktu `settings.json` z testem starego rekordu; nowe pliki konfiguracji).
- **Cel:** aplikacja zna nowe ustawienia (`profilePath`, `packagesRoot`, `dockerMode`), czyta `packages.json`, wczytuje profil (zmienna `SERVICESCHECKER_PROFILE` przed polem), utrzymuje `profile-cache.json` i udostępnia połączoną konfigurację czterech list z pochodzeniem i listą odrzuconych wpisów (spec §4.2–4.5, §5.1).
- **Pliki:** encje i enumy w `src/ServicesChecker.Domain` (źródło paczki, wdrożenie, `postDeploy`, tryb Dockera, pochodzenie elementu, stan profilu); rozszerzenie `AppSettings`; interfejsy w `src/ServicesChecker.Application/Interfaces` (repozytorium `packages.json`, usługa profilu, usługa połączonej konfiguracji); implementacje w `src/ServicesChecker.Infrastructure/Persistence` i nowym katalogu `Configuration` (czytnik profilu, kopia podręczna, walidator, łączenie); jedna klasa ze stałymi nazw plików konfiguracji i stanu (źródło prawdy dla T8); rejestracja w `InfrastructureServiceExtensions`; testy w `tests/ServicesChecker.Domain.Tests` i `tests/ServicesChecker.Infrastructure.Tests`.
- **Interfejsy:**
  - usługa profilu: wczytaj (z limitem czasu, domyślnie 10 s, i anulowaniem) → wynik: zawartość profilu albo brak + stan (`None`, `Loaded`, `Cached` z czasem kopii, `Unavailable` z powodem) + ścieżka + informacja, czy ścieżka pochodzi ze zmiennej;
  - usługa połączonej konfiguracji: pobierz (opcjonalnie z ponownym wczytaniem profilu) → cztery listy elementów `(element, pochodzenie)`, lista problemów `(plik, wpis, powód)`, stan profilu; wołają ją GUI (T6, T7) i MCP (T5) na każde wywołanie;
  - repozytorium `packages.json`: odczyt dwóch list; brak pliku = puste listy; zapis nie jest potrzebny (edycja ręczna).
- **Niezmienniki i pułapki:**
  - klucz łączenia `name` (usługi, źródła, wdrożenia) i `filePath` (logi), bez rozróżniania wielkości liter; lokalny zastępuje profilowy w całości (`LocalOverride`);
  - kopia podręczna nadpisywana wyłącznie po udanym wczytaniu i walidacji schematu, atomowo (plik tymczasowy i podmiana z ponowieniem: zapisują ją GUI i `--mcp`); kopia z innej ścieżki niż bieżąca albo uszkodzona = brak kopii;
  - `schemaVersion` wyższy niż obsługiwany = profil niedostępny z powodem „zaktualizuj aplikację”; brak = 1;
  - niepoprawny wpis (każda reguła spec §4.3–4.4: brak pola, zła wartość enuma, `target` zakorzeniony (`\x`, `C:x`) / z segmentem `..` / zaczynający się od `_` / poza folderem roboczym po `GetFullPath`, `installDir` albo `postDeploy.command` nieabsolutne, `extract` bez pliku ZIP, `inner` bez `newestFolder`, limit czasu ≤ 0, `keepBackups` < 1, pusta nazwa usługi albo procesu, duplikat klucza w tym samym pliku) jest odrzucany z problemem; reszta działa; po połączeniu: `from` istnieje, `target` unikalny i niezagnieżdżony w innym (problem dla obu wpisów);
  - `profilePath` i `packagesRoot` względne = nieustawione z problemem (GUI i `--mcp` mają różne katalogi bieżące);
  - odczyt udziału nie blokuje wątku UI: czytnik profilu za abstrakcją, limit czasu przez `Task.Run` + `WaitAsync` (anulowanie nie przerywa otwarcia pliku na SMB); test limitu z wstrzykniętym opóźnieniem, bez adresów hostów;
  - istniejące repozytoria `services.json` i `logfiles.json` bez zmiany formatu; brak try/catch przy uszkodzonym JSON w obecnych repozytoriach nie jest zmieniany poza nowym kodem;
  - serializacja jak w istniejących repozytoriach (System.Text.Json, camelCase); nowe enumy jako tekst camelCase, odczyt bez wielkości liter; istniejący liczbowy `theme` nadal się wczytuje.
- **Testy:** `settings.json` sprzed SC-1 (z liczbowym `theme`) wczytuje się z wartościami domyślnymi i zachowuje stare pola; zapis dopisuje nowe pola; względny `packagesRoot` → problem i stan „nieustawiony”; `target` `\AppA`, `C:AppA`, zdublowany i zagnieżdżony odrzucone; uszkodzona kopia przy niedostępnym profilu → `Unavailable`; zmienna ma pierwszeństwo przed polem; profil niedostępny z kopią → stan `Cached` z czasem i elementy z kopii; bez kopii → `Unavailable` i tylko lokalne; profil uszkodzony nie nadpisuje kopii; kopia z innej ścieżki ignorowana; nowszy `schemaVersion` odrzucony z powodem; lokalny element o nazwie profilowej zastępuje go z pochodzeniem `LocalOverride`; porównanie kluczy bez wielkości liter; każdy rodzaj niepoprawnego wpisu daje problem z plikiem, wpisem i powodem, a pozostałe wpisy działają; `from` wskazujące źródło z profilu jest poprawne dla wdrożenia lokalnego; limit czasu udziału kończy się stanem `Unavailable`, nie zawieszeniem.
- **Zależności:** brak.

### T2. Infrastruktura operacji: blokady, stan, raport i dziennik

- **size:** L (współbieżność między procesami GUI i `--mcp`: blokady i odczyt-modyfikacja-zapis wspólnego pliku stanu).
- **Cel:** operacje na tym samym źródle albo wdrożeniu wykluczają się między procesami użytkownika (spec §5.6); `deploy-state.json` aktualizowany bez utraty zapisów przy dwóch procesach (spec §4.6); każda operacja zwraca raport i dopisuje go do dziennika (spec §5.7).
- **Pliki:** interfejsy w `src/ServicesChecker.Application/Interfaces/Services` (blokada operacji, magazyn stanu, dziennik operacji); model raportu i stanu w `src/ServicesChecker.Domain`; implementacje w `src/ServicesChecker.Infrastructure` (nowy katalog `Operations`); testy w `tests/ServicesChecker.Infrastructure.Tests`; nowy konsolowy projekt pomocniczy `tests/ServicesChecker.TestHelper` w `ServicesChecker.sln` (drugi proces dla testów blokad, stanu i dziennika; używają go też T4 i T5).
- **Interfejsy:**
  - blokada: spróbuj zająć zakres (`source:<nazwa>`, `deployment:<nazwa>`) → uchwyt do zwolnienia albo informacja „zajęte”; nigdy nie czeka; uchwyt można przekazać operacji wołanej pod tą samą blokadą (T4 „Aktualizuj”);
  - magazyn stanu: odczyt; aktualizacja funkcją `stan → nowy stan` wykonywana atomowo względem innych procesów; uszkodzony albo brakujący plik = stan pusty + ostrzeżenie zwracane wołającemu; nieudany zapis = wynik z kodem „stan niezapisany”, nie wyjątek;
  - raport: status `Success | NoChange | Warning | Failed | RolledBack`, kroki (kod, argumenty, czas, wynik), różnice plików, wyjście komendy, błędy jako kody z argumentami (tekst powstaje w warstwie prezentacji: UI przez zasoby, MCP po angielsku);
  - dziennik: dopisanie raportu do `logs\operations-<yyyyMMdd>.log` obok exe; przy pierwszym zapisie dnia usuwa pliki starsze niż 14 dni.
- **Niezmienniki i pułapki:**
  - blokada = plik w katalogu `locks` obok exe otwarty z `FileShare.None` (system zwalnia go przy śmierci procesu), zwalniana przy wyjątku i z dowolnego wątku; nie nazwany mutex (powinowactwo do wątku, rekurencyjny; plan-review P1-06);
  - nazwa pliku blokady z nazwy elementu musi być bezpieczna (znaki niedozwolone, długość: np. skrót) i bez wielkości liter jak klucze konfiguracji;
  - odczyt i zapis stanu pod krótką blokadą pliku stanu (jedyna blokada, która czeka, z limitem kilku sekund; podmiana pada przy otwartym czytelniku, P1-08); każdy czytelnik (GUI, `get_status`) przez magazyn stanu; zapis do pliku tymczasowego i podmiana; dwie równoległe aktualizacje różnych wpisów obie widoczne po zakończeniu;
  - dziennik dopisywany z `FileShare.ReadWrite` i krótkim ponowieniem (piszą GUI i `--mcp`); nie może wywrócić operacji: błąd zapisu dziennika jest połykany po zapisaniu na stderr / Trace;
  - nic w tym tasku nie pisze na stdout (T5 wymaga czystego stdout).
- **Testy:** druga próba zajęcia tego samego zakresu w tym samym i w drugim procesie dostaje „zajęte”; różne zakresy nie kolidują; blokada zwolniona po wyjątku w operacji i po `await` na innym wątku; blokada procesu zabitego w trakcie jest do zajęcia po jego śmierci; dwie równoległe aktualizacje stanu z dwóch procesów nie gubią żadnej zmiany; zapis stanu przy równoległym czytelniku z drugiego procesu się udaje; dwa procesy dopisują do dziennika i oba wpisy są w pliku; uszkodzony plik stanu daje stan pusty i ostrzeżenie, a następny zapis tworzy poprawny plik; dziennik dopisuje raport z datą i usuwa pliki starsze niż 14 dni; błąd zapisu dziennika nie zmienia wyniku operacji. Testy międzyprocesowe uruchamiają pomocniczy proces testowy (nie wątki w jednym procesie).
- **Zależności:** brak.

### T8. Wydanie: CI, ochrona plików przy autoaktualizacji, blokada przy `--mcp`

- **size:** M (dwa niezależne zachowania w warstwie infrastruktury i UI plus workflow).
- **Cel:** push na `develop` i `feat/**` oraz pull requesty uruchamiają build i testy bez publikacji (AC11); skrypt aktualizacji pomija wszystkie pliki z listy chronionej i katalog `logs` (AC10); aktualizacja nie startuje, gdy działa inny proces tego samego exe, a UI pokazuje komunikat z PID (spec §5.11).
- **Pliki:** nowy `.github/workflows/ci.yml`; `src/ServicesChecker.Infrastructure/Services/GitHubUpdateService.cs`; miejsce startu aktualizacji w `src/ServicesChecker.UI/ViewModels/MainWindowViewModel.cs`; klasa stałych nazw plików z T1; testy w `tests/ServicesChecker.Infrastructure.Tests` i `tests/ServicesChecker.UI.Tests`.
- **Interfejsy:** usługa aktualizacji zwraca przed podmianą wynik „zablokowane przez procesy: <PID-y>”; skrypt generowany z listy chronionej (nie z ręcznie wpisanych nazw).
- **Niezmienniki i pułapki:**
  - `release.yml` bez zmian; `ci.yml` bez tagów, wydań i uprawnień zapisu;
  - wykluczenia skryptu: każda nazwa z listy chronionej (istniejące `settings.json`, `services.json`, `logfiles.json`, `_update.log` oraz nowe `packages.json`, `profile-cache.json`, `deploy-state.json`) i katalog `logs`; cytowanie nazw w skrypcie `cmd`;
  - wykrycie innych procesów: ten sam pełny path exe, z pominięciem własnego PID; proces, którego ścieżki nie da się odczytać (np. podniesione uprawnienia), a ma tę samą nazwę, liczy się jako blokujący;
  - skrypt tuż przed `robocopy` ponownie sprawdza procesy tego exe (działający → koniec bez kopii, wpis w `_update.log`); `robocopy` z krótkimi `/R:` i `/W:` (P1-16);
  - komunikat dla użytkownika przez zasoby `.resx`: T8 zakłada plik zasobów (angielski) z dostępem z XAML i VM, a T7 i T6 go rozszerzają.
- **Testy:** test kontraktowy: każda stała z listy plików chronionych występuje w wykluczeniach wygenerowanego skryptu, a katalog `logs` jest wykluczony; skrypt ma ponowne sprawdzenie procesów przed kopią oraz `/R:` i `/W:`; dodanie nowej stałej bez wpisu na listę chronioną nie jest możliwe bez czerwonego testu (lista to jedno miejsce); aktualizacja przy działającym drugim procesie tego samego exe zwraca „zablokowane” z jego PID i nie tworzy skryptu; proces o tej samej nazwie z nieczytelną ścieżką blokuje; inny exe o innej nazwie nie blokuje; VM pokazuje komunikat z PID.
- **Zależności:** T1 (stałe nazw), T2 (nazwa pliku stanu i katalog dziennika).

### T3. Pobieranie paczek

- **size:** L (bezpieczeństwo: zip-slip i ucieczka `target` z folderu roboczego; atomowa podmiana katalogu; bez Codexa review robi `reviewer`).
- **Cel:** dla każdego źródła wybór elementu wg `pick` / `pattern` / `orderBy` / `inner`, kopia albo rozpakowanie w `packagesRoot\_staging`, podmiana `packagesRoot\<target>` dopiero po sukcesie, pomijanie paczki już pobranej, „pobierz wszystko” z niezależnymi źródłami, anulowanie (spec §5.2, AC2).
- **Pliki:** interfejs w `src/ServicesChecker.Application/Interfaces/Services` (pobieranie); implementacja w `src/ServicesChecker.Infrastructure/Operations` (lub `Packages`); rozszerzenie `IFileSystemService` tylko jeśli potrzebne do testowalności; testy w `tests/ServicesChecker.Infrastructure.Tests` na prawdziwym systemie plików w katalogu tymczasowym.
- **Interfejsy:** pobierz źródło (nazwa, `force`, postęp, anulowanie) → raport z tożsamością i wyświetlaną wersją; pobierz wszystkie (`force`, postęp, anulowanie) → raport na źródło; wariant „pobierz źródło” pod blokadą `source:` trzymaną już przez wołającego (T4 „Aktualizuj”); odczyt „pobranej wersji” źródła ze stanu (dla UI i MCP).
- **Niezmienniki i pułapki:**
  - `packagesRoot` nieustawiony albo nieistniejący po próbie utworzenia → błąd bez zmian;
  - wybór: tylko górny poziom `source`; ukryte foldery pomijane; remis po kluczu sortowania rozstrzyga nazwa malejąco; `inner` wiele dopasowań → najnowszy wg czasu modyfikacji;
  - tożsamość wg spec §4.6 (`newestFolder` bez `inner`: z liczbą plików i łącznym rozmiarem, więc folder dopisywany przez build zostanie pobrany ponownie); brak tożsamości po którejkolwiek stronie = różne; `wholeFolder` zawsze kopiowany;
  - tuż przed podmianą kontrola, że pełna ścieżka `target` leży ściśle pod `packagesRoot` (druga linia obrony za walidatorem T1);
  - rozpakowanie odrzuca całe archiwum, gdy którykolwiek wpis wychodzi poza katalog docelowy; uszkodzony ZIP = błąd;
  - podmiana: stary `target` usuwany albo przenoszony dopiero po pełnym przygotowaniu nowego; błąd podmiany nie zostawia pustego `target` (np. przeniesienie starego do `_staging`, potem przeniesienie nowego, potem usunięcie starego; błąd → powrót starego);
  - staging zawsze sprzątany (także przy anulowaniu i wyjątku); osierocone katalogi `_staging` z poprzednich przebiegów sprzątane na początku operacji;
  - blokada `source:<nazwa>` na czas operacji; zajęta → raport „operacja w toku”;
  - niepowodzenie jednego źródła w „pobierz wszystko” nie przerywa pozostałych.
- **Testy:** `newestFolder` wybiera folder z najpóźniejszym czasem utworzenia i kopiuje go; `newestFolder` + `inner` rozpakowuje dopasowany ZIP z wybranego folderu; `newestFile` wybiera najnowszy ZIP wg modyfikacji i rozpakowuje; `wholeFolder` kopiuje cały katalog; `orderBy: name` sortuje po nazwie; udział niedostępny → błąd z katalogiem, poprzedni wynik nietknięty, inne źródła pobrane; pusty katalog → błąd „brak pasujących”, poprzedni nietknięty; uszkodzony ZIP → błąd, staging usunięty, poprzedni nietknięty; ZIP z wpisem `..\` → odrzucony bez zapisu poza katalogiem; anulowanie w trakcie kopii → poprzedni nietknięty, staging usunięty; ta sama tożsamość → „aktualne” bez kopiowania, `force` kopiuje; folder `newestFolder` z nowym plikiem po pobraniu → pobrany ponownie; `wholeFolder` za drugim razem znów kopiowany; `target` spoza folderu roboczego (z pominięciem walidatora) → błąd bez zmian; `packagesRoot` nieustawiony → błąd bez zmian; równoległe pobranie tego samego źródła → drugie „operacja w toku”.
- **Zależności:** T1, T2.

### T4. Wdrożenie, przywrócenie i „Aktualizuj”

- **size:** L (maszyna stanów z cofaniem, sterowanie usługami i procesami, wspólny stan).
- **Cel:** kopia nakładkowa z wykluczeniami, porównaniem plików, kopią zapasową, sprzątaniem wg manifestu, zatrzymaniem i startem usług, komendą po wdrożeniu i sprawdzeniem endpointów; ręczne przywrócenie poprzedniej wersji; akcja „Aktualizuj” = pobierz + wdróż (spec §5.3–5.5, AC3–AC5).
- **Pliki:** interfejs w `src/ServicesChecker.Application/Interfaces/Services` (wdrożenia); implementacja w `src/ServicesChecker.Infrastructure/Operations`; rozszerzenie `IWindowsServiceManager` i `WindowsServiceManager` (zatrzymanie / start z podanym limitem czasu, rozróżnialne błędy: brak usługi, brak uprawnień, przekroczony czas); nowa abstrakcja procesów (zabicie po nazwie, uruchomienie komendy z limitem czasu i przechwyceniem wyjścia); diff liniowy plików porównywanych; testy w `tests/ServicesChecker.Infrastructure.Tests`.
- **Interfejsy:** wdróż (nazwa, `force`, postęp, anulowanie tylko przed zatrzymaniem usług) → raport; przywróć (nazwa, postęp) → raport; aktualizuj (nazwa, `force`, postęp) → raport łączny; odczyt wdrożonej i pobranej wersji ze stanu (dla UI i MCP). Sprawdzanie endpointów przez istniejący `IRestEndpointChecker`.
- **Projekt szczegółowy (kolejność wdrożenia, maszyna stanów):**
  1. zajęcie blokad `deployment:<nazwa>` i `source:<from>`;
  2. walidacja całości (`installDir`, pobrany folder `from`, istnienie wszystkich usług, istnienie `postDeploy.command`, uprawnienia do sterowania usługami, jeśli da się je sprawdzić bez zatrzymywania; najnowsza kopia `oczekująca` → „niedokończone wdrożenie: przywróć”); błąd → koniec bez zmian;
  3. porównanie tożsamości z ostatnio udanie wdrożoną (bez `force`) → `NoChange`; brak tożsamości po którejkolwiek stronie = różne;
  4. lista plików (wykluczenia, `compareFiles` osobno); pusta → `Failed` „brak plików do wdrożenia” przed usługami;
  5. zatrzymanie usług w kolejności z `killOnStopTimeout` i dodatkowymi 30 s; błąd → start usług zatrzymanych w tym przebiegu, koniec `Failed` bez zmian w plikach;
  6. kopia zapasowa (nadpisywane; dodane łącznie z porównywanymi, których brak; do usunięcia = poprzedni manifest minus wszystkie pliki paczki przed wykluczeniami minus pasujące do bieżących wykluczeń i `compareFiles`; poprzednia tożsamość instalacji z informacją o sukcesie i manifest) zapisana w całości i zarejestrowana w stanie jako `oczekująca` przed pierwszym zapisem do instalacji; poprzedni przebieg tej samej paczki padł w kroku 10 → bez nowej kopii, użyta najnowsza; błąd kopii → częściowa usunięta, start usług, `Failed` bez zmian;
  7. kopia plików i przeniesienie usuniętych do kopii zapasowej; nowy manifest = pliki skopiowane w tym kroku; błąd (także w kroku 8) → przywrócenie z kopii, start usług, `RolledBack`; nieudane cofnięcie → `Failed` z listą nieodtworzonych plików, usługi zatrzymane, kopia zostaje `oczekująca`;
  8. `compareFiles` (różni się → raport z diffem, bez nadpisania; brak w instalacji → kopia poza manifestem);
  9. zapis manifestu, tożsamości instalacji (bez sukcesu) i kopii jako `pełnej`; nieudany zapis → `Warning` „stan niezapisany” (kopia zostaje `oczekująca`, więc następne wdrożenie wymusi przywrócenie);
  10. `postDeploy`; błąd lub limit czasu (zabicie drzewa procesu) → usługi zostają zatrzymane, `Failed` z kodem i ostatnimi liniami wyjścia, tożsamość niezapisana;
  11. start usług w odwrotnej kolejności; nie wstaje → `Warning`;
  12. `verifyEndpoints` (2xx, ponawianie co 5 s do limitu) → nieudany `Warning`;
  13. zapis tożsamości jako udanie wdrożonej, retencja kopii `pełnych` (`keepBackups`; `oczekująca` nigdy; usuwane wyłącznie katalogi w formacie znacznika czasu), dziennik.
- **Niezmienniki i pułapki:**
  - pliki spoza manifestu i spoza paczki nigdy nie są usuwane ani nadpisywane; manifest pusty (pierwsze wdrożenie albo uszkodzony stan) = brak sprzątania;
  - `excludeDirs: ["*"]` = tylko pliki z korzenia paczki; wzorce względne do korzenia paczki, bez wielkości liter;
  - kopia zapasowa w `packagesRoot\_backups\<segment>\<czas>`, nigdy w `installDir`; `<segment>` = oczyszczona nazwa wdrożenia + krótki skrót, z kontrolą zawierania pod `_backups` (nazwa `..` czy z `\` nie wskaże innego katalogu); nazwy katalogów kopii sortowalne czasowo;
  - przywrócenie: odwrotność kroku 6–8 z najnowszej kopii, także `oczekującej` (brak pliku w kopii przerwanego przebiegu = plik nieruszony); stan = tożsamość instalacji i manifest z kopii, udanie wdrożona = ta sama tylko, gdy jej przebieg się udał; zużyta kopia usunięta; brak kopii → `Failed` bez zmian; przywrócenie też zatrzymuje i startuje usługi oraz sprawdza endpointy;
  - „Aktualizuj” zajmuje `deployment:` i `source:` raz na całość i woła pobieranie T3 w wariancie pod trzymaną blokadą;
  - każdy proces potomny (`postDeploy`) ma przekierowane stdin (zamknięte zaraz po starcie), stdout i stderr: w trybie `--mcp` uchwyty std to potoki protokołu (P1-11);
  - brak uprawnień do usług (odmowa dostępu) jest błędem z kodem „wymagane uprawnienia administratora”, nie wyjątkiem;
  - kill tylko procesów z `killOnStopTimeout`; nazwa z `.exe` i bez traktowana tak samo;
  - wyjście komendy ograniczone (np. ostatnie 200 linii), kodowanie odczytu tolerancyjne;
  - anulowanie po zatrzymaniu usług nie przerywa kroków 6–13 w połowie (operacja kończy się w stanie spójnym);
  - testy nie wymagają uprawnień administratora: usługi przez atrapę `IWindowsServiceManager`; procesy (kill, `postDeploy`) prawdziwe, uruchamiane przez test (mały proces pomocniczy albo `cmd /c` z kodem wyjścia).
- **Testy:** test zachowania (usługi przez atrapę) na każdy wiersz S14–S26 i S35–S39 tabeli scenariuszy, z tą samą nazwą i wynikiem (S37 jednostkowo: stan z kopią `oczekującą` i instalacją w połowie przygotowany przez test), a ponadto: kolejność zatrzymania i odwrotna startu; ponowne wdrożenie po błędzie `postDeploy` bez `force` nie jest pomijane; `postDeploy` po limicie czasu zabity z drzewem procesów; `wholeFolder` nigdy `NoChange`; kopia `oczekująca` po nieudanym cofnięciu nietknięta przez retencję; „Aktualizuj” z nową paczką nie dostaje „operacja w toku” od samego siebie, a równoległe pobranie tego źródła z drugiego procesu tak; równoległe wdrożenie tego samego → drugie „operacja w toku”; wdrożenie o nazwie `..` nic nie tworzy ani nie usuwa poza `_backups`; `postDeploy` czytający stdin nie wisi.
- **Zależności:** T1, T2, T3.

### T7. Zakładka Configuration, oznaczenia profilu i Docker opcjonalny

- **size:** M (warstwa UI i jej adaptery; jedna zmiana w menedżerze kontenerów).
- **Cel:** ustawienia profilu, folderu roboczego i trybu Dockera w UI; stan profilu i „Odśwież profil”; listy usług i logów w UI pochodzą z połączonej konfiguracji, a elementy z profilu są oznaczone i bez edycji; Docker ukryty albo z komunikatem wg trybu (spec §5.9 Configuration, §5.10, AC1, AC8, AC9).
- **Pliki:** `src/ServicesChecker.UI/ViewModels/ConfigurationTabViewModel.cs`, `Views/ConfigurationTabView.axaml`, `ViewModels/ServicesTabViewModel.cs`, `Views/ServicesTabView.axaml`, `ViewModels/StatisticsTabViewModel.cs`, `Views/StatisticsTabView.axaml`; wykrycie dostępności Dockera w `src/ServicesChecker.Infrastructure/Services` (menedżer kontenerów / magazynu); zasoby `.resx` (rozszerzenie pliku z T6/T8); testy w `tests/ServicesChecker.UI.Tests` i `tests/ServicesChecker.Infrastructure.Tests`.
- **Interfejsy:** VM ustawień zapisuje `profilePath`, `packagesRoot`, `dockerMode` przez istniejące repozytorium ustawień (ścieżka względna odrzucona z komunikatem, bez zapisu); pole profilu wyłączone z informacją, gdy ustawiona jest zmienna; usługa Dockera zwraca stan `NotInstalled | NotRunning | Running`.
- **Niezmienniki i pułapki:**
  - edycja i usuwanie elementów z pochodzeniem `Profile` niemożliwe; dodanie lokalnego o tej samej nazwie tworzy `LocalOverride`; zapis lokalnych list nie zapisuje elementów z profilu do `services.json` / `logfiles.json`;
  - `disabled` i `auto` bez Dockera: brak jakiegokolwiek uruchomienia `docker` (sprawdzane testem z atrapą uruchamiania procesu); obecny pusty `catch` w liście kontenerów zastąpiony stanem `NotRunning` z komunikatem;
  - zmiana trybu działa bez restartu;
  - wszystkie nowe teksty przez zasoby.
- **Testy:** zapis ustawień utrwala trzy pola; względna ścieżka profilu albo folderu roboczego → komunikat, nic nie zapisane; zmienna ustawiona → pole wyłączone i widoczna ścieżka ze zmiennej; stan profilu `Cached` pokazuje czas kopii, `Unavailable` powód; „Odśwież profil” wczytuje ponownie; element z profilu nie daje się edytować ani usunąć; lokalny o tej samej nazwie widoczny jako nadpisanie; zapis listy lokalnej nie zawiera elementów z profilu; `disabled` → brak elementów Dockera i zero wywołań `docker`; `auto` bez polecenia `docker` → jak `disabled`; `enabled` przy niedziałającym demonie → komunikat zamiast pustej listy; zmiana trybu odświeża widok bez restartu.
- **Zależności:** T1, T8 (plik zasobów).

### T6. Zakładka „Packages” i zasoby tekstów

- **size:** M (nowa zakładka w warstwie UI; logika w T3/T4).
- **Cel:** zakładka z sekcją źródeł i sekcją wdrożeń, akcjami Pobierz / Pobierz wszystko / anuluj / Aktualizuj / Wdróż / Przywróć z opcją „wymuś”, potwierdzeniem przed zatrzymaniem usług (z listą usług i komendą `postDeploy`), panelem raportu i stanami pustym, braku folderu roboczego, błędów konfiguracji i trwającej operacji (spec §5.9 Packages, AC8).
- **Pliki:** nowy VM i widok zakładki w `src/ServicesChecker.UI/ViewModels` i `Views`; `MainWindowViewModel.cs` (zmieniony już przez T8), `MainWindow.axaml`, `App.axaml.cs` (rejestracja wg wzorca z `CLAUDE.md` repo „Adding New Tab to UI”); rozszerzenie pliku zasobów `.resx` z T8 i jego użycie w XAML; formatowanie kodów raportu na tekst przez zasoby; testy w `tests/ServicesChecker.UI.Tests`.
- **Interfejsy:** VM woła połączoną konfigurację (T1), pobieranie (T3) i wdrożenia (T4); wiersze pokazują nazwę, pochodzenie, wersję pobraną i wdrożoną, wskaźnik nowszej (pobrana ≠ udanie wdrożona, ze stanu, bez dostępu do udziału; ten sam w `get_status`); wynik operacji to raport (T2) wyświetlany w panelu.
- **Niezmienniki i pułapki:**
  - operacje poza wątkiem UI; aktualizacje kolekcji i właściwości na wątku UI;
  - przyciski elementu zablokowane w czasie jego operacji; inne elementy dostępne; „operacja w toku” z innego procesu (MCP) pokazana jako błąd w raporcie, nie wyjątek;
  - potwierdzenie przed każdą akcją zatrzymującą usługi; anulowanie potwierdzenia nie uruchamia niczego;
  - styl i kolory zgodne z istniejącymi zakładkami (motyw jasny i ciemny);
  - brak MessageBoxów (aplikacja ich nie używa): błędy w panelu raportu.
- **Testy:** brak wpisów → stan pusty z instrukcją; `packagesRoot` nieustawiony → komunikat i zablokowane akcje; odrzucone wpisy widoczne z powodem; „Pobierz” wywołuje pobieranie i pokazuje raport; „Wdróż” bez potwierdzenia nie wywołuje wdrożenia; z potwierdzeniem wywołuje z `force` z opcji; w czasie operacji przyciski elementu nieaktywne, innego aktywne; raport z diffem i wyjściem komendy widoczny; „operacja w toku” pokazana jako błąd; teksty zakładki pochodzą z zasobów.
- **Zależności:** T1, T3, T4, T8 (plik zasobów; T7 też go rozszerza).

### T5. Serwer MCP (`--mcp`)

- **size:** L (granica bezpieczeństwa: destrukcyjne narzędzia z allowlistą; czystość protokołu stdio).
- **Cel:** `ServicesChecker.exe --mcp` uruchamia serwer MCP przez stdio bez inicjalizacji Avalonii, z siedmioma narzędziami ze spec §5.8, działającymi na połączonej konfiguracji przy zamkniętym GUI (AC7).
- **Pliki:** `src/ServicesChecker.UI/Program.cs` (rozgałęzienie przed Avalonią); nowy projekt biblioteki `src/ServicesChecker.Mcp` (host, narzędzia, formatowanie wyników po angielsku) dodany do `ServicesChecker.sln` i referencjonowany przez UI; `Directory.Packages.props` (`ModelContextProtocol` 2.x, `Microsoft.Extensions.Hosting`; wymagane podniesienie `Microsoft.Extensions.*` z 9.0.1 do 10.x: SDK 2.4.1 zależy od abstrakcji 10.0.x, P1-23); nowy projekt testów `tests/ServicesChecker.Mcp.Tests` (jednostkowe narzędzi + integracyjny na prawdziwym procesie).
- **Interfejsy:** narzędzia `get_status`, `start_service`, `stop_service` (`name`), `fetch_packages` (`names?`, `force?`), `deploy`, `update` (`name`, `force?`), `rollback` (`name`); wyniki tekstowe (angielski) z treści raportów; błąd narzędzia dla nazw spoza konfiguracji z listą dostępnych; adnotacje destrukcyjności; powiadomienia o postępie, gdy klient poda token; nazwa serwera `servicechecker`, wersja z `AssemblyInformationalVersion`.
- **Niezmienniki i pułapki:**
  - stdout wyłącznie dla protokołu: logowanie hosta na stderr, żadnego `Console.Write` w kodzie wołanym w trybie MCP; kodowanie UTF-8 bez BOM;
  - proces z podsystemem WinExe musi działać z przekierowanymi uchwytami std (sprawdzone testem integracyjnym na zbudowanym exe, nie tylko na bibliotece);
  - konfiguracja (profil + lokalne) wczytywana na początku każdego wywołania; brak konfiguracji → puste listy i komunikat, nie błąd startu;
  - `start_service` / `stop_service` tylko dla elementów typu usługa Windows z połączonej listy; endpointy REST i kontenery odrzucane; usługa z `stopServices` wdrożenia, którego blokada `deployment:` jest zajęta → „operacja w toku: <wdrożenie>” (próba zajęcia tej blokady na czas sterowania);
  - każde wywołanie narzędzia (nazwa, argumenty, status) dopisywane przez dziennik z T2;
  - klient zamyka stdin w trakcie operacji → nowe wywołania odrzucane, trwająca operacja kończy się przed wyjściem procesu (`ShutdownTimeout` hosta ≥ najdłuższa operacja albo jawne oczekiwanie); kopia `oczekująca` z T4 zabezpiecza przypadek zabicia procesu;
  - brak narzędzi przyjmujących ścieżki, komendy lub nazwy procesów;
  - wspólna rejestracja DI z GUI (`AddInfrastructure`) bez zależności od Avalonii;
  - publikacja single-file bez trimmingu (rejestracja narzędzi przez refleksję działa);
  - test integracyjny kopiuje wynik builda UI do katalogu tymczasowego z własną konfiguracją obok exe (aplikacja czyta konfigurację z katalogu exe), bez nowego kontraktu konfiguracji.
- **Testy:** klient MCP uruchamia prawdziwy `ServicesChecker.exe --mcp` (nazwa z `AssemblyName` projektu UI), inicjalizuje sesję i dostaje siedem narzędzi z opisami i adnotacjami; `get_status` zwraca elementy z profilu i lokalne z pochodzeniem; nazwa spoza konfiguracji → błąd narzędzia z listą dostępnych i brak wywołań usług; `start_service` na endpoint REST → błąd; brak konfiguracji → puste listy i komunikat; `fetch_packages` na prawdziwych plikach w katalogu tymczasowym zwraca raport; `deploy` z atrapą usług w teście jednostkowym zwraca raport `Success`; brak uprawnień → błąd narzędzia z powodem; w całej sesji testowej stdout zawiera wyłącznie poprawne komunikaty JSON-RPC; `deploy` z `postDeploy`, który pisze na stdout i czyta stdin (exe, test integracyjny), nie psuje sesji: stdout czysty, następne żądanie obsłużone; `stop_service` zostawia wpis w dzienniku operacji; `stop_service` usługi wdrożenia w trakcie operacji → „operacja w toku”; zamknięcie stdin w trakcie `deploy` → operacja dokończona, stan spójny; GUI zamknięte nie wpływa na działanie (proces startuje samodzielnie).
- **Zależności:** T1, T2, T3, T4.

### T9. Dokumentacja i przykłady

- **size:** M (cztery pliki dokumentacji i test przykładów; bez Codexa idzie do bramki jako nierecenzowany).
- **Cel:** README opisuje profil (zmienna i pole, łączenie, kopia), `packages.json` (pola źródeł i wdrożeń z odwołaniem do przykładów), zakładkę „Packages”, tryb Dockera, serwer MCP (rejestracja w Claude Code: `claude mcp add servicechecker -- "<ścieżka>\ServicesChecker.exe" --mcp`, uprawnienia dziedziczone po kliencie) i ostrzeżenie o zaufaniu do profilu (`postDeploy`); uwaga, że „Aktualizuj” na źródle `wholeFolder` zawsze wdraża (zatrzymuje usługi); przykłady z ogólnymi wartościami.
- **Pliki:** `README.md`; nowe `docs/examples/packages.example.json` i `docs/examples/profile.example.json`; `CLAUDE.md` repo (krótkie sekcje: nowe pliki konfiguracji, projekt MCP, warstwa operacji).
- **Interfejsy:** przykłady są poprawne względem walidatora z T1.
- **Niezmienniki i pułapki:** zero danych konkretnej organizacji; `CLAUDE.md` repo dopisywany po sekcjach, bez przepisywania całości.
- **Testy:** test wczytuje oba przykłady przez prawdziwy walidator i nie zgłasza problemów.
- **Zależności:** T1–T8.

## Część końcowa specyficzna dla funkcji

### Ekrany i stany do weryfikacji wizualnej

Aplikacja jednojęzyczna (angielski); motyw jasny i ciemny dla każdego stanu.

| Ekran | Stany |
|---|---|
| Packages | brak wpisów (pusty z instrukcją); `packagesRoot` nieustawiony; dane (źródła i wdrożenia z pochodzeniem i wersjami, wskaźnik nowszej); odrzucone wpisy; trwająca operacja; potwierdzenie z listą usług i komendą; raport `Success`, `Warning`, `Failed` z wyjściem komendy, raport z diffem |
| Configuration | profil wczytany; z kopii (czas); niedostępny (powód); ścieżka ze zmiennej (pole wyłączone); tryby Dockera; listy usług i logów z elementami z profilu (bez edycji) i nadpisaniem lokalnym |
| Services | Docker `disabled` (brak kontenerów); `enabled` przy niedziałającym demonie (komunikat) |
| Statistics | sekcja Dockera ukryta przy `disabled` |
| Główne okno | komunikat blokady aktualizacji z PID |

### Scenariusze (kryterium → „co gdy”)

Środowisko E2E: prawdziwy system plików w katalogu tymczasowym, prawdziwe archiwa ZIP, prawdziwy proces `ServicesChecker.exe --mcp`, prawdziwe procesy dla kill i `postDeploy`; usługi Windows przez atrapę menedżera usług (tworzenie usług wymaga uprawnień, których sesja nie ma; prawdziwe usługi sprawdza odbiór Tomka).

| # | Kryterium / „co gdy” | Oczekiwany wynik |
|---|---|---|
| S1 | AC1 profil polem / zmienną | cztery listy połączone z pochodzeniem w GUI i w `get_status` |
| S2 | AC1 pole i zmienna naraz | wygrywa zmienna; UI pokazuje zmienną |
| S3 | AC1 profil niedostępny, jest kopia / brak kopii | `Cached` z czasem / `Unavailable` i tylko lokalne |
| S4 | AC1 profil uszkodzony / nowszy schemat | jak niedostępny, kopia nienadpisana |
| S5 | AC1 wpis niepoprawny / zdublowany | odrzucony z powodem, reszta działa |
| S6 | AC1 stary `settings.json` | wartości domyślne, stare pola zachowane |
| S7 | AC2 każdy tryb wyboru i akcji | oczekiwana zawartość `packagesRoot\<target>` |
| S8 | AC2 udział niedostępny w „pobierz wszystko” | błąd źródła, poprzedni wynik nietknięty, inne pobrane |
| S9 | AC2 pusty katalog | „brak pasujących”, poprzedni nietknięty |
| S10 | AC2 ZIP uszkodzony / z `..\` | błąd, staging usunięty, nic poza katalogiem |
| S11 | AC2 anulowanie w połowie | poprzedni nietknięty, staging usunięty |
| S12 | AC2 paczka już pobrana / `force` | „aktualne” / ponowne pobranie |
| S13 | AC2 `packagesRoot` nieustawiony / zły `target` | operacja zablokowana z komunikatem |
| S14 | AC3 pełne wdrożenie | `Success`, pliki, kolejność usług, komenda, endpoint, kopia, manifest |
| S15 | AC3 usługa nie istnieje / brak uprawnień | `Failed` przed zmianą |
| S16 | AC3 usługa nie zatrzymuje się (z listą kill / bez) | kill i sukces / `Failed`, usługi przywrócone |
| S17 | AC3 plik zablokowany w trakcie kopii | `RolledBack`, pliki jak przed, usługi wstały |
| S18 | AC3 `postDeploy` błąd / limit czasu | `Failed`, usługi zatrzymane, wyjście w raporcie, wersja niezapisana |
| S19 | AC3 plik porównywany różny / brak w instalacji | nienadpisany + diff / skopiowany |
| S20 | AC3 ta sama paczka / `force` | `NoChange` bez usług / wdrożenie |
| S21 | AC3 źródło niepobrane | „najpierw pobierz” |
| S22 | AC3 usługa nie startuje / endpoint milczy | `Warning` z nazwą / adresem |
| S23 | AC3 plik zniknął z paczki / plik lokalny | do kopii zapasowej / nietknięty |
| S24 | AC3 retencja i uszkodzony stan | najstarsza kopia usunięta; wdrożenie bez pomijania i sprzątania |
| S25 | AC4 przywrócenie / bez kopii | stan sprzed wdrożenia / `Failed` bez zmian |
| S26 | AC5 „Aktualizuj” z nową paczką / bez | pobranie + wdrożenie / `NoChange` |
| S27 | AC6 równoległa operacja GUI + MCP / zabity proces | druga „operacja w toku”, po zakończeniu pierwszej druga rusza / blokada zwolniona |
| S28 | AC7 sesja MCP: lista narzędzi, czysty stdout | siedem narzędzi, wyłącznie JSON-RPC na stdout |
| S29 | AC7 nazwa spoza konfiguracji / brak konfiguracji / brak uprawnień | błąd z listą / puste listy / błąd z powodem |
| S30 | AC8 stany zakładek | zgodnie z tabelą ekranów (weryfikacja wizualna) |
| S31 | AC9 tryby Dockera | brak wywołań `docker` / komunikat |
| S32 | AC10 aktualizacja / działający `--mcp` | pliki chronione i `logs` nietknięte / aktualizacja zablokowana z PID |
| S33 | AC11 CI | workflow uruchomiony na pushu `feat/**` i zielony |
| S34 | AC12 czystość | grep diffu gałęzi listą nazw spoza repo pusty |
| S35 | AC3 plik z manifestu dopisany do wykluczeń / porównywanych; pusta paczka po wykluczeniach | nietknięty / `Failed` przed usługami |
| S36 | AC3 błąd kopii zapasowej / nieudane cofnięcie | `Failed`, pliki nietknięte, usługi wstały / `Failed` z listą, usługi zatrzymane, wdrożenie odmawia do przywrócenia |
| S37 | AC3 proces zginął w trakcie kopii (zabity proces pomocniczy) | wdrożenie odmawia; przywrócenie odtwarza stan sprzed |
| S38 | AC3 ponowienie po nieudanej komendzie się udaje | przywrócenie wraca do wersji sprzed pierwszej próby |
| S39 | AC4 wdrożenie skopiowało brakujący plik porównywany | przywrócenie go usuwa |
| S40 | AC7 komenda pisze na stdout i czyta stdin / klient kończy sesję w trakcie `deploy` | protokół czysty, następne żądanie obsłużone / operacja dokończona |

### Odbiór dla Tomka

| Co zrobić | Co ma być widać |
|---|---|
| Zainstalować build z gałęzi, w Configuration wskazać profil zespołu (plik spoza repo) | stan „wczytany”, listy z oznaczeniem profilu |
| Odłączyć udział (np. bez VPN) i „Odśwież profil” | stan „z kopii” z czasem, listy nadal widoczne |
| W Packages „Pobierz wszystko” | foldery w folderze roboczym jak po dotychczasowym skrypcie; drugie kliknięcie: „aktualne” |
| „Aktualizuj” na wdrożeniu z komendą po wdrożeniu | potwierdzenie z listą usług; usługi zatrzymane, pliki podmienione bez konfiguracji, komenda wykonana, usługi wstały, endpoint 200, raport `Success` |
| „Wdróż” na wdrożeniu bez podkatalogów i z plikiem porównywanym | podkatalogi i wykluczony plik nietknięte; różnice pliku porównywanego w raporcie |
| „Przywróć” | poprzednia wersja plików, usługi wstały |
| W Claude Code: `claude mcp add` i prośba „zaktualizuj <wdrożenie>” | Claude wywołuje `update`, raport jak wyżej, GUI może być zamknięte |
| Uruchomić aktualizację aplikacji przy działającym `--mcp` | komunikat z PID, brak aktualizacji |
| GUI uruchomione jako administrator, `--mcp` bez podniesienia: wdrożenie tego samego z obu naraz | druga strona „operacja w toku”, bez błędu dostępu do pliku blokady |
| Ustawić Docker `disabled` | brak elementów Dockera |

### Dane do odbioru

Profil zespołu z rzeczywistymi ścieżkami, usługami i komendą po wdrożeniu przygotowuje Tomek poza repo (szkic w archiwum sesji planisty). Do scenariuszy wystarczają dane generowane przez testy w katalogu tymczasowym.
