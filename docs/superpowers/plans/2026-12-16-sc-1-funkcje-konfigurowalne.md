# Plan SC-1: pobieranie paczek, wdrożenia, profil konfiguracji i serwer MCP

## Nagłówek

- **Cel:** aplikacja wczytuje profil zespołu i łączy go z konfiguracją lokalną; pobiera paczki ze źródeł do folderu roboczego, wdraża je kopią nakładkową z kopią zapasową, przywróceniem i sprawdzeniem po starcie; udostępnia to wszystko w nowej zakładce „Packages” i przez serwer MCP `ServicesChecker.exe --mcp`; Docker staje się opcjonalny; autoaktualizacja chroni nowe pliki; `develop` dostaje CI.
- **Linki:** spec `docs/superpowers/specs/2026-12-16-sc-1-funkcje-konfigurowalne-design.md` (sekcje cytowane jako „spec §n”, kryteria jako AC1–AC12); roadmapa `docs/roadmap.md` (wiersz SC-1); raport plan-review `docs/superpowers/reviews/2026-12-17-sc-1-plan-review.md`.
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
  - kopia podręczna nadpisywana wyłącznie po udanym wczytaniu i walidacji schematu; kopia z innej ścieżki niż bieżąca nie jest używana;
  - `schemaVersion` wyższy niż obsługiwany = profil niedostępny z powodem „zaktualizuj aplikację”;
  - niepoprawny wpis (brak pola, zła wartość enuma, `target` absolutny / z `..` / zaczynający się od `_`, `installDir` nieabsolutny, `extract` bez pliku ZIP, duplikat klucza w tym samym pliku) jest odrzucany z problemem; reszta działa; `from` sprawdzane po połączeniu;
  - odczyt udziału nie blokuje wątku UI (asynchronicznie z limitem czasu);
  - istniejące repozytoria `services.json` i `logfiles.json` bez zmiany formatu; brak try/catch przy uszkodzonym JSON w obecnych repozytoriach nie jest zmieniany poza nowym kodem;
  - serializacja jak w istniejących repozytoriach (System.Text.Json, camelCase); enumy jako tekst.
- **Testy:** `settings.json` sprzed SC-1 wczytuje się z wartościami domyślnymi i zachowuje stare pola; zapis dopisuje nowe pola; zmienna ma pierwszeństwo przed polem; profil niedostępny z kopią → stan `Cached` z czasem i elementy z kopii; bez kopii → `Unavailable` i tylko lokalne; profil uszkodzony nie nadpisuje kopii; kopia z innej ścieżki ignorowana; nowszy `schemaVersion` odrzucony z powodem; lokalny element o nazwie profilowej zastępuje go z pochodzeniem `LocalOverride`; porównanie kluczy bez wielkości liter; każdy rodzaj niepoprawnego wpisu daje problem z plikiem, wpisem i powodem, a pozostałe wpisy działają; `from` wskazujące źródło z profilu jest poprawne dla wdrożenia lokalnego; limit czasu udziału kończy się stanem `Unavailable`, nie zawieszeniem.
- **Zależności:** brak.

### T2. Infrastruktura operacji: blokady, stan, raport i dziennik

- **size:** L (współbieżność między procesami GUI i `--mcp`: blokady i odczyt-modyfikacja-zapis wspólnego pliku stanu).
- **Cel:** operacje na tym samym źródle albo wdrożeniu wykluczają się między procesami użytkownika (spec §5.6); `deploy-state.json` aktualizowany bez utraty zapisów przy dwóch procesach (spec §4.6); każda operacja zwraca raport i dopisuje go do dziennika (spec §5.7).
- **Pliki:** interfejsy w `src/ServicesChecker.Application/Interfaces/Services` (blokada operacji, magazyn stanu, dziennik operacji); model raportu i stanu w `src/ServicesChecker.Domain`; implementacje w `src/ServicesChecker.Infrastructure` (nowy katalog `Operations`); testy w `tests/ServicesChecker.Infrastructure.Tests`.
- **Interfejsy:**
  - blokada: spróbuj zająć zakres (`source:<nazwa>`, `deployment:<nazwa>`) → uchwyt do zwolnienia albo informacja „zajęte”; nigdy nie czeka;
  - magazyn stanu: odczyt; aktualizacja funkcją `stan → nowy stan` wykonywana atomowo względem innych procesów; uszkodzony albo brakujący plik = stan pusty + ostrzeżenie zwracane wołającemu;
  - raport: status `Success | NoChange | Warning | Failed | RolledBack`, kroki (kod, argumenty, czas, wynik), różnice plików, wyjście komendy, błędy jako kody z argumentami (tekst powstaje w warstwie prezentacji: UI przez zasoby, MCP po angielsku);
  - dziennik: dopisanie raportu do `logs\operations-<yyyyMMdd>.log` obok exe; przy pierwszym zapisie dnia usuwa pliki starsze niż 14 dni.
- **Niezmienniki i pułapki:**
  - blokada zwalniana przy wyjątku i przy śmierci procesu (porzucona blokada nie blokuje na zawsze; np. nazwany mutex z obsługą porzucenia albo plik z wyłącznym otwarciem);
  - nazwa obiektu blokady z nazwy elementu musi być bezpieczna (znaki niedozwolone, długość) i nie może kolidować dla różnych nazw różniących się wielkością liter w sposób niezamierzony: zakres porównywany bez wielkości liter jak klucze konfiguracji;
  - przestrzeń nazw blokad w sesji użytkownika (bez wymogu uprawnień do obiektów globalnych);
  - zapis stanu: zapis do pliku tymczasowego i podmiana, pod blokadą pliku stanu; dwie równoległe aktualizacje różnych wpisów obie widoczne po zakończeniu;
  - dziennik nie może wywrócić operacji: błąd zapisu dziennika jest połykany po zapisaniu na stderr / Trace;
  - nic w tym tasku nie pisze na stdout (T5 wymaga czystego stdout).
- **Testy:** druga próba zajęcia tego samego zakresu w tym samym i w drugim procesie dostaje „zajęte”; różne zakresy nie kolidują; blokada zwolniona po wyjątku w operacji; blokada procesu zabitego w trakcie jest do zajęcia po jego śmierci; dwie równoległe aktualizacje stanu z dwóch procesów nie gubią żadnej zmiany; uszkodzony plik stanu daje stan pusty i ostrzeżenie, a następny zapis tworzy poprawny plik; dziennik dopisuje raport z datą i usuwa pliki starsze niż 14 dni; błąd zapisu dziennika nie zmienia wyniku operacji. Testy międzyprocesowe uruchamiają pomocniczy proces testowy (nie wątki w jednym procesie).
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
  - komunikat dla użytkownika przez zasoby `.resx` (infrastruktura zasobów powstaje w T6; jeśli T8 idzie przed T6, T8 zakłada plik zasobów, a T6 go rozszerza).
- **Testy:** test kontraktowy: każda stała z listy plików chronionych występuje w wykluczeniach wygenerowanego skryptu, a katalog `logs` jest wykluczony; dodanie nowej stałej bez wpisu na listę chronioną nie jest możliwe bez czerwonego testu (lista to jedno miejsce); aktualizacja przy działającym drugim procesie tego samego exe zwraca „zablokowane” z jego PID i nie tworzy skryptu; proces o tej samej nazwie z nieczytelną ścieżką blokuje; inny exe o innej nazwie nie blokuje; VM pokazuje komunikat z PID.
- **Zależności:** T1 (stałe nazw), T2 (nazwa pliku stanu i katalog dziennika).

### T3. Pobieranie paczek

- **size:** M (silnik plikowy w jednej warstwie; blokady i stan z T2).
- **Cel:** dla każdego źródła wybór elementu wg `pick` / `pattern` / `orderBy` / `inner`, kopia albo rozpakowanie w `packagesRoot\_staging`, podmiana `packagesRoot\<target>` dopiero po sukcesie, pomijanie paczki już pobranej, „pobierz wszystko” z niezależnymi źródłami, anulowanie (spec §5.2, AC2).
- **Pliki:** interfejs w `src/ServicesChecker.Application/Interfaces/Services` (pobieranie); implementacja w `src/ServicesChecker.Infrastructure/Operations` (lub `Packages`); rozszerzenie `IFileSystemService` tylko jeśli potrzebne do testowalności; testy w `tests/ServicesChecker.Infrastructure.Tests` na prawdziwym systemie plików w katalogu tymczasowym.
- **Interfejsy:** pobierz źródło (nazwa, `force`, postęp, anulowanie) → raport z tożsamością i wyświetlaną wersją; pobierz wszystkie (`force`, postęp, anulowanie) → raport na źródło; odczyt „pobranej wersji” źródła ze stanu (dla UI i MCP).
- **Niezmienniki i pułapki:**
  - `packagesRoot` nieustawiony albo nieistniejący po próbie utworzenia → błąd bez zmian;
  - wybór: tylko górny poziom `source`; ukryte foldery pomijane; remis po kluczu sortowania rozstrzyga nazwa malejąco; `inner` wiele dopasowań → najnowszy wg czasu modyfikacji;
  - tożsamość wg spec §4.6; `wholeFolder` bez tożsamości (zawsze kopiowane);
  - rozpakowanie odrzuca całe archiwum, gdy którykolwiek wpis wychodzi poza katalog docelowy; uszkodzony ZIP = błąd;
  - podmiana: stary `target` usuwany albo przenoszony dopiero po pełnym przygotowaniu nowego; błąd podmiany nie zostawia pustego `target` (np. przeniesienie starego do `_staging`, potem przeniesienie nowego, potem usunięcie starego; błąd → powrót starego);
  - staging zawsze sprzątany (także przy anulowaniu i wyjątku); osierocone katalogi `_staging` z poprzednich przebiegów sprzątane na początku operacji;
  - blokada `source:<nazwa>` na czas operacji; zajęta → raport „operacja w toku”;
  - niepowodzenie jednego źródła w „pobierz wszystko” nie przerywa pozostałych.
- **Testy:** `newestFolder` wybiera folder z najpóźniejszym czasem utworzenia i kopiuje go; `newestFolder` + `inner` rozpakowuje dopasowany ZIP z wybranego folderu; `newestFile` wybiera najnowszy ZIP wg modyfikacji i rozpakowuje; `wholeFolder` kopiuje cały katalog; `orderBy: name` sortuje po nazwie; udział niedostępny → błąd z katalogiem, poprzedni wynik nietknięty, inne źródła pobrane; pusty katalog → błąd „brak pasujących”, poprzedni nietknięty; uszkodzony ZIP → błąd, staging usunięty, poprzedni nietknięty; ZIP z wpisem `..\` → odrzucony bez zapisu poza katalogiem; anulowanie w trakcie kopii → poprzedni nietknięty, staging usunięty; ta sama tożsamość → „aktualne” bez kopiowania, `force` kopiuje; `packagesRoot` nieustawiony → błąd bez zmian; równoległe pobranie tego samego źródła → drugie „operacja w toku”.
- **Zależności:** T1, T2.

### T4. Wdrożenie, przywrócenie i „Aktualizuj”

- **size:** L (maszyna stanów z cofaniem, sterowanie usługami i procesami, wspólny stan).
- **Cel:** kopia nakładkowa z wykluczeniami, porównaniem plików, kopią zapasową, sprzątaniem wg manifestu, zatrzymaniem i startem usług, komendą po wdrożeniu i sprawdzeniem endpointów; ręczne przywrócenie poprzedniej wersji; akcja „Aktualizuj” = pobierz + wdróż (spec §5.3–5.5, AC3–AC5).
- **Pliki:** interfejs w `src/ServicesChecker.Application/Interfaces/Services` (wdrożenia); implementacja w `src/ServicesChecker.Infrastructure/Operations`; rozszerzenie `IWindowsServiceManager` i `WindowsServiceManager` (zatrzymanie / start z podanym limitem czasu, rozróżnialne błędy: brak usługi, brak uprawnień, przekroczony czas); nowa abstrakcja procesów (zabicie po nazwie, uruchomienie komendy z limitem czasu i przechwyceniem wyjścia); diff liniowy plików porównywanych; testy w `tests/ServicesChecker.Infrastructure.Tests`.
- **Interfejsy:** wdróż (nazwa, `force`, postęp, anulowanie tylko przed zatrzymaniem usług) → raport; przywróć (nazwa, postęp) → raport; aktualizuj (nazwa, `force`, postęp) → raport łączny; odczyt wdrożonej i pobranej wersji ze stanu (dla UI i MCP). Sprawdzanie endpointów przez istniejący `IRestEndpointChecker`.
- **Projekt szczegółowy (kolejność wdrożenia, maszyna stanów):**
  1. zajęcie blokad `deployment:<nazwa>` i `source:<from>`;
  2. walidacja całości (`installDir`, pobrany folder `from`, istnienie wszystkich usług, istnienie `postDeploy.command`, uprawnienia do sterowania usługami, jeśli da się je sprawdzić bez zatrzymywania); błąd → koniec bez zmian;
  3. porównanie tożsamości z ostatnio udanie wdrożoną (bez `force`) → `NoChange`;
  4. lista plików (wykluczenia, `compareFiles` osobno);
  5. zatrzymanie usług w kolejności z `killOnStopTimeout` i dodatkowymi 30 s; błąd → start usług zatrzymanych w tym przebiegu, koniec `Failed` bez zmian w plikach;
  6. kopia zapasowa (nadpisywane, lista dodanych, do usunięcia wg manifestu, poprzednia tożsamość i manifest) zapisana w całości przed pierwszym zapisem do instalacji;
  7. kopia plików i przeniesienie usuniętych do kopii zapasowej; błąd → przywrócenie z kopii, start usług, `RolledBack`;
  8. `compareFiles` (różni się → raport z diffem, bez nadpisania; brak w instalacji → kopia);
  9. zapis manifestu i kopii w stanie;
  10. `postDeploy`; błąd lub limit czasu (zabicie drzewa procesu) → usługi zostają zatrzymane, `Failed` z kodem i ostatnimi liniami wyjścia, tożsamość niezapisana;
  11. start usług w odwrotnej kolejności; nie wstaje → `Warning`;
  12. `verifyEndpoints` (2xx, ponawianie co 5 s do limitu) → nieudany `Warning`;
  13. zapis tożsamości jako wdrożonej, retencja kopii (`keepBackups`), dziennik.
- **Niezmienniki i pułapki:**
  - pliki spoza manifestu i spoza paczki nigdy nie są usuwane ani nadpisywane; manifest pusty (pierwsze wdrożenie albo uszkodzony stan) = brak sprzątania;
  - `excludeDirs: ["*"]` = tylko pliki z korzenia paczki; wzorce względne do korzenia paczki, bez wielkości liter;
  - kopia zapasowa w `packagesRoot\_backups\<wdrożenie>\<czas>`, nigdy w `installDir`; nazwy katalogów kopii sortowalne czasowo;
  - przywrócenie: odwrotność kroku 6–7 z najnowszej kopii, potem stan = tożsamość i manifest z kopii, zużyta kopia usunięta; brak kopii → `Failed` bez zmian; przywrócenie też zatrzymuje i startuje usługi oraz sprawdza endpointy;
  - brak uprawnień do usług (odmowa dostępu) jest błędem z kodem „wymagane uprawnienia administratora”, nie wyjątkiem;
  - kill tylko procesów z `killOnStopTimeout`; nazwa z `.exe` i bez traktowana tak samo;
  - wyjście komendy ograniczone (np. ostatnie 200 linii), kodowanie odczytu tolerancyjne;
  - anulowanie po zatrzymaniu usług nie przerywa kroków 6–13 w połowie (operacja kończy się w stanie spójnym);
  - testy nie wymagają uprawnień administratora: usługi przez atrapę `IWindowsServiceManager`; procesy (kill, `postDeploy`) prawdziwe, uruchamiane przez test (mały proces pomocniczy albo `cmd /c` z kodem wyjścia).
- **Testy:** pełne wdrożenie kopiuje pliki bez wykluczeń, zatrzymuje usługi w kolejności i startuje w odwrotnej, uruchamia komendę, sprawdza endpoint, zapisuje kopię, manifest i tożsamość, `Success`; usługa z listy nie istnieje → `Failed` przed zatrzymaniem czegokolwiek; brak uprawnień → `Failed` z kodem, nic nie zmienione; usługa nie zatrzymuje się → kill procesu z listy i sukces; bez listy → `Failed`, usługi zatrzymane w przebiegu wystartowane, pliki nietknięte; plik w instalacji zablokowany w trakcie kopii → `RolledBack`, pliki jak przed wdrożeniem, usługi wystartowane; `postDeploy` z kodem ≠ 0 → `Failed`, usługi zatrzymane, wyjście w raporcie, ponowne wdrożenie bez `force` nie jest pomijane; `postDeploy` przekracza czas → proces zabity, jak wyżej; plik porównywany różny → nienadpisany, diff w raporcie; brak w instalacji → skopiowany; ta sama tożsamość → `NoChange` bez wywołań usług, `force` wdraża; źródło niepobrane → „najpierw pobierz”; usługa nie startuje → `Warning`; endpoint nie odpowiada → `Warning` z adresem; plik usunięty z paczki, a obecny w manifeście → przeniesiony do kopii; plik lokalny spoza manifestu nietknięty; trzecie wdrożenie przy `keepBackups: 2` usuwa najstarszą kopię; uszkodzony stan → wdrożenie bez pomijania i bez sprzątania z ostrzeżeniem; przywrócenie przywraca nadpisane, usuwa dodane, przywraca usunięte, stan wskazuje poprzednią wersję; przywrócenie bez kopii → `Failed` bez zmian; „Aktualizuj” bez nowej paczki → `NoChange` bez wywołań usług; „Aktualizuj” z nową paczką → pobranie i wdrożenie; równoległe wdrożenie tego samego → drugie „operacja w toku”.
- **Zależności:** T1, T2, T3.

### T7. Zakładka Configuration, oznaczenia profilu i Docker opcjonalny

- **size:** M (warstwa UI i jej adaptery; jedna zmiana w menedżerze kontenerów).
- **Cel:** ustawienia profilu, folderu roboczego i trybu Dockera w UI; stan profilu i „Odśwież profil”; listy usług i logów w UI pochodzą z połączonej konfiguracji, a elementy z profilu są oznaczone i bez edycji; Docker ukryty albo z komunikatem wg trybu (spec §5.9 Configuration, §5.10, AC1, AC8, AC9).
- **Pliki:** `src/ServicesChecker.UI/ViewModels/ConfigurationTabViewModel.cs`, `Views/ConfigurationTabView.axaml`, `ViewModels/ServicesTabViewModel.cs`, `Views/ServicesTabView.axaml`, `ViewModels/StatisticsTabViewModel.cs`, `Views/StatisticsTabView.axaml`; wykrycie dostępności Dockera w `src/ServicesChecker.Infrastructure/Services` (menedżer kontenerów / magazynu); zasoby `.resx` (rozszerzenie pliku z T6/T8); testy w `tests/ServicesChecker.UI.Tests` i `tests/ServicesChecker.Infrastructure.Tests`.
- **Interfejsy:** VM ustawień zapisuje `profilePath`, `packagesRoot`, `dockerMode` przez istniejące repozytorium ustawień; pole profilu wyłączone z informacją, gdy ustawiona jest zmienna; usługa Dockera zwraca stan `NotInstalled | NotRunning | Running`.
- **Niezmienniki i pułapki:**
  - edycja i usuwanie elementów z pochodzeniem `Profile` niemożliwe; dodanie lokalnego o tej samej nazwie tworzy `LocalOverride`; zapis lokalnych list nie zapisuje elementów z profilu do `services.json` / `logfiles.json`;
  - `disabled` i `auto` bez Dockera: brak jakiegokolwiek uruchomienia `docker` (sprawdzane testem z atrapą uruchamiania procesu); obecny pusty `catch` w liście kontenerów zastąpiony stanem `NotRunning` z komunikatem;
  - zmiana trybu działa bez restartu;
  - wszystkie nowe teksty przez zasoby.
- **Testy:** zapis ustawień utrwala trzy pola; zmienna ustawiona → pole wyłączone i widoczna ścieżka ze zmiennej; stan profilu `Cached` pokazuje czas kopii, `Unavailable` powód; „Odśwież profil” wczytuje ponownie; element z profilu nie daje się edytować ani usunąć; lokalny o tej samej nazwie widoczny jako nadpisanie; zapis listy lokalnej nie zawiera elementów z profilu; `disabled` → brak elementów Dockera i zero wywołań `docker`; `auto` bez polecenia `docker` → jak `disabled`; `enabled` przy niedziałającym demonie → komunikat zamiast pustej listy; zmiana trybu odświeża widok bez restartu.
- **Zależności:** T1.

### T6. Zakładka „Packages” i zasoby tekstów

- **size:** M (nowa zakładka w warstwie UI; logika w T3/T4).
- **Cel:** zakładka z sekcją źródeł i sekcją wdrożeń, akcjami Pobierz / Pobierz wszystko / anuluj / Aktualizuj / Wdróż / Przywróć z opcją „wymuś”, potwierdzeniem przed zatrzymaniem usług (z listą usług i komendą `postDeploy`), panelem raportu i stanami pustym, braku folderu roboczego, błędów konfiguracji i trwającej operacji (spec §5.9 Packages, AC8).
- **Pliki:** nowy VM i widok zakładki w `src/ServicesChecker.UI/ViewModels` i `Views`; `MainWindowViewModel.cs`, `MainWindow.axaml`, `App.axaml.cs` (rejestracja wg wzorca z `CLAUDE.md` repo „Adding New Tab to UI”); infrastruktura zasobów `.resx` (angielski) i jej użycie w XAML; formatowanie kodów raportu na tekst przez zasoby; testy w `tests/ServicesChecker.UI.Tests`.
- **Interfejsy:** VM woła połączoną konfigurację (T1), pobieranie (T3) i wdrożenia (T4); wiersze pokazują nazwę, pochodzenie, wersję pobraną i wdrożoną, wskaźnik nowszej; wynik operacji to raport (T2) wyświetlany w panelu.
- **Niezmienniki i pułapki:**
  - operacje poza wątkiem UI; aktualizacje kolekcji i właściwości na wątku UI;
  - przyciski elementu zablokowane w czasie jego operacji; inne elementy dostępne; „operacja w toku” z innego procesu (MCP) pokazana jako błąd w raporcie, nie wyjątek;
  - potwierdzenie przed każdą akcją zatrzymującą usługi; anulowanie potwierdzenia nie uruchamia niczego;
  - styl i kolory zgodne z istniejącymi zakładkami (motyw jasny i ciemny);
  - brak MessageBoxów (aplikacja ich nie używa): błędy w panelu raportu.
- **Testy:** brak wpisów → stan pusty z instrukcją; `packagesRoot` nieustawiony → komunikat i zablokowane akcje; odrzucone wpisy widoczne z powodem; „Pobierz” wywołuje pobieranie i pokazuje raport; „Wdróż” bez potwierdzenia nie wywołuje wdrożenia; z potwierdzeniem wywołuje z `force` z opcji; w czasie operacji przyciski elementu nieaktywne, innego aktywne; raport z diffem i wyjściem komendy widoczny; „operacja w toku” pokazana jako błąd; teksty zakładki pochodzą z zasobów.
- **Zależności:** T1, T3, T4 (T7 i T8 mogą rozszerzać ten sam plik zasobów).

### T5. Serwer MCP (`--mcp`)

- **size:** L (granica bezpieczeństwa: destrukcyjne narzędzia z allowlistą; czystość protokołu stdio).
- **Cel:** `ServicesChecker.exe --mcp` uruchamia serwer MCP przez stdio bez inicjalizacji Avalonii, z siedmioma narzędziami ze spec §5.8, działającymi na połączonej konfiguracji przy zamkniętym GUI (AC7).
- **Pliki:** `src/ServicesChecker.UI/Program.cs` (rozgałęzienie przed Avalonią); nowy projekt biblioteki `src/ServicesChecker.Mcp` (host, narzędzia, formatowanie wyników po angielsku) dodany do `ServicesChecker.sln` i referencjonowany przez UI; `Directory.Packages.props` (`ModelContextProtocol` 2.x, `Microsoft.Extensions.Hosting`; podniesienie `Microsoft.Extensions.*` do 10.x, jeśli wymaga tego SDK); nowy projekt testów `tests/ServicesChecker.Mcp.Tests` (jednostkowe narzędzi + integracyjny na prawdziwym procesie).
- **Interfejsy:** narzędzia `get_status`, `start_service`, `stop_service` (`name`), `fetch_packages` (`names?`, `force?`), `deploy`, `update` (`name`, `force?`), `rollback` (`name`); wyniki tekstowe (angielski) z treści raportów; błąd narzędzia dla nazw spoza konfiguracji z listą dostępnych; adnotacje destrukcyjności; powiadomienia o postępie, gdy klient poda token; nazwa serwera `servicechecker`, wersja z `AssemblyInformationalVersion`.
- **Niezmienniki i pułapki:**
  - stdout wyłącznie dla protokołu: logowanie hosta na stderr, żadnego `Console.Write` w kodzie wołanym w trybie MCP; kodowanie UTF-8 bez BOM;
  - proces z podsystemem WinExe musi działać z przekierowanymi uchwytami std (sprawdzone testem integracyjnym na zbudowanym exe, nie tylko na bibliotece);
  - konfiguracja (profil + lokalne) wczytywana na początku każdego wywołania; brak konfiguracji → puste listy i komunikat, nie błąd startu;
  - `start_service` / `stop_service` tylko dla elementów typu usługa Windows z połączonej listy; endpointy REST i kontenery odrzucane;
  - brak narzędzi przyjmujących ścieżki, komendy lub nazwy procesów;
  - wspólna rejestracja DI z GUI (`AddInfrastructure`) bez zależności od Avalonii;
  - publikacja single-file bez trimmingu (rejestracja narzędzi przez refleksję działa);
  - test integracyjny kopiuje wynik builda UI do katalogu tymczasowego z własną konfiguracją obok exe (aplikacja czyta konfigurację z katalogu exe), bez nowego kontraktu konfiguracji.
- **Testy:** klient MCP uruchamia prawdziwy `ServicesChecker.UI.exe --mcp`, inicjalizuje sesję i dostaje siedem narzędzi z opisami i adnotacjami; `get_status` zwraca elementy z profilu i lokalne z pochodzeniem; nazwa spoza konfiguracji → błąd narzędzia z listą dostępnych i brak wywołań usług; `start_service` na endpoint REST → błąd; brak konfiguracji → puste listy i komunikat; `fetch_packages` na prawdziwych plikach w katalogu tymczasowym zwraca raport; `deploy` z atrapą usług w teście jednostkowym zwraca raport `Success`; brak uprawnień → błąd narzędzia z powodem; w całej sesji testowej stdout zawiera wyłącznie poprawne komunikaty JSON-RPC; GUI zamknięte nie wpływa na działanie (proces startuje samodzielnie).
- **Zależności:** T1, T2, T3, T4.

### T9. Dokumentacja i przykłady

- **size:** S.
- **Cel:** README opisuje profil (zmienna i pole, łączenie, kopia), `packages.json` (pola źródeł i wdrożeń z odwołaniem do przykładów), zakładkę „Packages”, tryb Dockera, serwer MCP (rejestracja w Claude Code: `claude mcp add servicechecker -- "<ścieżka>\ServicesChecker.exe" --mcp`, uprawnienia dziedziczone po kliencie) i ostrzeżenie o zaufaniu do profilu (`postDeploy`); przykłady z ogólnymi wartościami.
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

Środowisko E2E: prawdziwy system plików w katalogu tymczasowym, prawdziwe archiwa ZIP, prawdziwy proces `ServicesChecker.UI.exe --mcp`, prawdziwe procesy dla kill i `postDeploy`; usługi Windows przez atrapę menedżera usług (tworzenie usług wymaga uprawnień, których sesja nie ma; prawdziwe usługi sprawdza odbiór Tomka).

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
| S27 | AC6 równoległa operacja GUI + MCP / zabity proces | druga „operacja w toku” / blokada zwolniona |
| S28 | AC7 sesja MCP: lista narzędzi, czysty stdout | siedem narzędzi, wyłącznie JSON-RPC na stdout |
| S29 | AC7 nazwa spoza konfiguracji / brak konfiguracji / brak uprawnień | błąd z listą / puste listy / błąd z powodem |
| S30 | AC8 stany zakładek | zgodnie z tabelą ekranów (weryfikacja wizualna) |
| S31 | AC9 tryby Dockera | brak wywołań `docker` / komunikat |
| S32 | AC10 aktualizacja / działający `--mcp` | pliki chronione i `logs` nietknięte / aktualizacja zablokowana z PID |
| S33 | AC11 CI | workflow uruchomiony na pushu `feat/**` i zielony |
| S34 | AC12 czystość | grep diffu gałęzi listą nazw spoza repo pusty |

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
| Ustawić Docker `disabled` | brak elementów Dockera |

### Dane do odbioru

Profil zespołu z rzeczywistymi ścieżkami, usługami i komendą po wdrożeniu przygotowuje Tomek poza repo (szkic w archiwum sesji planisty). Do scenariuszy wystarczają dane generowane przez testy w katalogu tymczasowym.
