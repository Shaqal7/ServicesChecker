# SC-1: pobieranie paczek, wdrożenia, profil konfiguracji i serwer MCP (spec)

- **ID:** SC-1 (wiersz w `docs/roadmap.md`). **Data:** 2026-12-16. **Status:** zaakceptowany przez Tomka 2026-12-17; doprecyzowany po plan-review 2026-12-17 (`docs/superpowers/reviews/2026-12-17-sc-1-plan-review.md`: stany błędu i kopie zapasowe wdrożenia, ścieżki, MCP).
- **Plan:** `docs/superpowers/plans/2026-12-16-sc-1-funkcje-konfigurowalne.md`.
- **Zasada nadrzędna:** w repo nie ma żadnych danych konkretnej organizacji (nazwy firm i produktów, adresy IP, udziały sieciowe, nazwy usług i kontenerów). Wszystkie przykłady w kodzie, testach i dokumentacji są zmyślone i ogólne (`App A`, `\\server\builds\appA`, `D:\Apps\AppA`).

## 1. Cel i powód

ServicesChecker ma być jednym narzędziem dla zespołu, który na stanowiskach testowych regularnie pobiera nowe wersje aplikacji z udziałów sieciowych, wgrywa je do katalogów instalacji obsługiwanych przez usługi Windows i sprawdza, czy wszystko wstało. Dziś robi się to skryptami i ręcznie: zatrzymanie usług, skopiowanie binarek z pominięciem konfiguracji, uruchomienie narzędzia aktualizującego bazę, start usług, sprawdzenie endpointów. SC-1 przenosi te czynności do aplikacji jako **ogólne funkcje sterowane konfiguracją**, a konfigurację wspólną dla zespołu dostarcza **profil** (plik JSON, np. na udziale). Dodatkowo aplikacja udostępnia **serwer MCP**, żeby Claude mógł sam pobrać najnowsze wersje, wdrożyć je i sprawdzić stan.

Sukces: kolega instaluje publiczny release, wskazuje profil zespołu i jednym przyciskiem „Aktualizuj” (albo prośbą do Claude'a) dostaje nową wersję aplikacji wdrożoną, usługi uruchomione i endpointy sprawdzone, bez ręcznego kopiowania i bez utraty lokalnej konfiguracji.

## 2. Zakres

**W zakresie:**
1. Profil konfiguracji: wskazanie ścieżki (pole + zmienna środowiskowa), wczytanie, kopia podręczna, łączenie z konfiguracją lokalną dla czterech list: usługi i endpointy REST, pliki logów, źródła paczek, wdrożenia.
2. Pobieranie paczek (źródła paczek): najnowszy folder / najnowszy plik / cały katalog → kopia albo rozpakowanie do folderu roboczego.
3. Wdrożenia: kopia nakładkowa z wykluczeniami do katalogu instalacji, zatrzymanie i start usług, komenda po wdrożeniu, porównanie plików konfiguracyjnych, kopia zapasowa, sprzątanie plików usuniętych z paczki, sprawdzenie po starcie, ręczne przywrócenie poprzedniej wersji, akcja „Aktualizuj”.
4. Serwer MCP w trybie bez okna (`ServicesChecker.exe --mcp`, stdio).
5. Nowa zakładka „Packages” i rozszerzenie zakładki „Configuration” (profil, folder roboczy, tryb Dockera, oznaczenie elementów z profilu).
6. Docker opcjonalny (tryb auto / włączony / wyłączony).
7. Ochrona nowych plików konfiguracji i stanu przy autoaktualizacji aplikacji; blokada autoaktualizacji, gdy działa proces `--mcp`.
8. Workflow CI (build + testy) dla `develop`, gałęzi `feat/**` i pull requestów, bez publikacji.
9. Zasoby `.resx` (angielski) dla wszystkich nowych tekstów UI.
10. Dokumentacja: README (konfiguracja, profil, MCP), przykładowy profil z ogólnymi wartościami, roadmapa.

**Poza zakresem:** przychodzący serwer REST (agent HTTP) z wersji firmowej; rejestr własnych skryptów (SC-2, pomysł); lokalizacja istniejących ekranów (osobny wiersz roadmapy); edytor źródeł i wdrożeń w UI (edycja w JSON-ie; kandydat na osobny wiersz); rotacja logów; tryb podmiany całego katalogu instalacji; wersjonowane katalogi z dowiązaniem.

**Anty-cele (porażka, nawet jeśli „działa”):**
- wdrożenie nadpisuje lokalną konfigurację aplikacji docelowej albo kasuje pliki, których aplikacja sama nie wgrała;
- nieudane pobranie zostawia folder roboczy w połowie (stary wynik skasowany, nowy niepełny);
- Claude przez MCP może zatrzymać dowolną usługę Windows, wykonać dowolną komendę albo pisać w dowolnej ścieżce;
- autoaktualizacja ServicesCheckera kasuje albo nadpisuje konfigurację użytkownika;
- jakiekolwiek dane konkretnej organizacji w repo.

## 3. Podejścia

**Serwer MCP.** (a) **Proces bez okna `--mcp` przez stdio — wybrane.** Claude Code uruchamia exe jako serwer MCP; brak portu, brak klucza, działa przy zamkniętym oknie; pakiet `ModelContextProtocol` (oficjalne SDK C#, wersja stabilna 2.x) z hostingiem `Microsoft.Extensions.Hosting`, bez ASP.NET Core. (b) Serwer HTTP w otwartej aplikacji — odrzucony: ASP.NET Core w paczce, port, klucz, wymóg otwartej aplikacji. (c) Osobny exe — odrzucony: drugi samodzielny plik z własnym runtime podwaja paczkę.

**Wdrożenie.** (a) **Kopia nakładkowa z ulepszeniami — wybrane** (odwzorowuje sprawdzoną praktykę zespołu, nie rusza lokalnego stanu; dochodzą: pomijanie tej samej wersji, kopia zapasowa poza instalacją, ręczne przywrócenie, sprzątanie wg manifestu, sprawdzenie po starcie). (b) Podmiana katalogu (nowy katalog + zachowane foldery + zamiana nazw) — odrzucona: wymaga pełnej listy „zachowaj”, pomyłka = utrata lokalnego stanu. (c) Wersjonowane katalogi z dowiązaniem `current` — odrzucone: wymaga przerejestrowania usług na nową ścieżkę.

**Profil.** Plik JSON wskazany ścieżką; profil jest bazą, lokalne wpisy wygrywają po nazwie; przy niedostępności używana jest ostatnia kopia.

## 4. Kontrakt konfiguracji

### 4.1 Pliki obok exe (`AppDomain.CurrentDomain.BaseDirectory`)

| Plik | Zawartość | Kto pisze | Chroniony przy autoaktualizacji |
|---|---|---|---|
| `settings.json` | ustawienia aplikacji (istniejący, rozszerzony) | UI | tak (już jest) |
| `services.json`, `logfiles.json` | lokalne listy (istniejące, bez zmiany formatu) | UI | tak (już są) |
| `packages.json` | lokalne `packageSources` i `deployments` | użytkownik (edycja ręczna) | **tak (nowy)** |
| `profile-cache.json` | kopia ostatnio poprawnie wczytanego profilu + ścieżka źródłowa + czas | aplikacja | **tak (nowy)** |
| `deploy-state.json` | stan pobrań i wdrożeń (tożsamości, manifesty, kopie) | aplikacja | **tak (nowy)** |
| `logs\operations-<yyyyMMdd>.log` | dziennik operacji (pobrania, wdrożenia, przywrócenia, akcje MCP) | aplikacja | katalog spoza paczki release, nie jest nadpisywany |

Jedna lista nazw plików chronionych w kodzie jest źródłem prawdy dla repozytoriów i skryptu aktualizacji (test kontraktowy pilnuje zgodności).

### 4.2 `settings.json` — nowe pola (wszystkie opcjonalne; brak = wartość domyślna)

| Pole | Typ | Domyślnie | Znaczenie |
|---|---|---|---|
| `profilePath` | string \| null | null | ścieżka pliku profilu (absolutna: lokalna albo UNC); względna = brak profilu z komunikatem |
| `packagesRoot` | string \| null | null | folder roboczy pobrań (absolutny); null albo względny = pobieranie i wdrożenia zablokowane z komunikatem |
| `dockerMode` | `"auto"` \| `"enabled"` \| `"disabled"` | `"auto"` | patrz 5.10 |

Stary `settings.json` bez tych pól wczytuje się bez błędu i bez utraty istniejących wartości; zapis dopisuje nowe pola.

### 4.3 `packages.json` i sekcje profilu

```json
{
  "packageSources": [
    { "name": "App A", "source": "\\\\server\\builds\\appA", "pick": "newestFolder",
      "inner": "AppA_*.zip", "action": "extract", "target": "AppA" },
    { "name": "App B", "source": "\\\\server\\builds\\appB", "pick": "newestFile",
      "pattern": "*.zip", "action": "extract", "target": "AppB" },
    { "name": "App B config", "source": "\\\\server\\config\\appB", "pick": "wholeFolder",
      "action": "copy", "target": "AppB-config" }
  ],
  "deployments": [
    { "name": "App B", "from": "App B", "installDir": "D:\\Apps\\AppB",
      "stopServices": ["AppB Host", "AppB Worker"], "killOnStopTimeout": ["AppB.Worker.exe"],
      "postDeploy": { "command": "D:\\Apps\\AppB\\AppB.Tool.exe", "args": "/upgrade", "timeoutSeconds": 600 },
      "verifyEndpoints": ["http://localhost:5000/live"], "keepBackups": 2 },
    { "name": "App A", "from": "App A", "installDir": "D:\\Apps\\AppA",
      "stopServices": ["AppA Service"], "excludeDirs": ["*"],
      "excludeFiles": ["database.properties"], "compareFiles": ["AppA.exe.config"] }
  ]
}
```

**Źródło paczki (`packageSources[]`):**

| Pole | Wymagane | Domyślnie | Reguła |
|---|---|---|---|
| `name` | tak | — | unikalne w obrębie pliku (bez rozróżniania wielkości liter) |
| `source` | tak | — | katalog (lokalny albo UNC) |
| `pick` | tak | — | `newestFolder` \| `newestFile` \| `wholeFolder` |
| `pattern` | nie | `*` dla folderów, `*.zip` dla plików | wzorzec nazwy kandydatów w `source` (tylko górny poziom) |
| `orderBy` | nie | `created` dla folderów, `modified` dla plików | `created` \| `modified` \| `name`; remis rozstrzyga nazwa malejąco |
| `inner` | nie | — | tylko z `newestFolder`: wzorzec pliku w wybranym folderze (górny poziom); wiele dopasowań → najnowszy wg `modified` |
| `action` | tak | — | `copy` \| `extract`; `extract` wymaga pliku `.zip` (z `newestFile` albo z `inner`) |
| `target` | tak | — | podkatalog folderu roboczego: względny i niezakorzeniony (bez litery dysku i wiodącego `\`), bez segmentu `..`, nie zaczyna się od `_` (zarezerwowane: `_staging`, `_backups`), po rozwinięciu leży pod folderem roboczym; po połączeniu unikalny i niezagnieżdżony w innym `target` (bez wielkości liter) |

**Wdrożenie (`deployments[]`):**

| Pole | Wymagane | Domyślnie | Reguła |
|---|---|---|---|
| `name` | tak | — | unikalne |
| `from` | tak | — | nazwa źródła paczki (po połączeniu z profilem); pliki do wdrożenia = jego folder w folderze roboczym |
| `installDir` | tak | — | ścieżka absolutna, musi istnieć |
| `stopServices` | nie | `[]` | usługi Windows zatrzymywane w tej kolejności, uruchamiane w odwrotnej |
| `stopTimeoutSeconds` | nie | 120 | na każdą usługę |
| `killOnStopTimeout` | nie | `[]` | nazwy procesów (z `.exe` albo bez) zabijane po przekroczeniu czasu zatrzymania |
| `excludeDirs` | nie | `[]` | wzorce podkatalogów paczki pomijanych przy kopii (względne do korzenia paczki); `*` = bez podkatalogów |
| `excludeFiles` | nie | `[]` | wzorce plików pomijanych przy kopii |
| `compareFiles` | nie | `[]` | wzorce plików nie nadpisywanych, tylko porównywanych (patrz 5.3) |
| `postDeploy` | nie | — | `{ command, args?, timeoutSeconds? = 600 }`; `command` absolutny; katalog roboczy = `installDir` |
| `startTimeoutSeconds` | nie | 120 | na każdą usługę |
| `verifyEndpoints` | nie | `[]` | adresy HTTP sprawdzane po starcie (sukces = odpowiedź 2xx w ciągu `verifyTimeoutSeconds`, ponawiane co 5 s) |
| `verifyTimeoutSeconds` | nie | 120 | łączny czas sprawdzania |
| `keepBackups` | nie | 2 | liczba zachowywanych kopii zapasowych (≥ 1) |

Wzorce: `*` i `?`, porównanie bez rozróżniania wielkości liter, ścieżki z `\`. Limity czasu: liczby całkowite > 0. Nazwy w `stopServices` i `killOnStopTimeout` niepuste.

### 4.4 Plik profilu

```json
{ "schemaVersion": 1, "services": [ ... ], "logFiles": [ ... ], "packageSources": [ ... ], "deployments": [ ... ] }
```

`services` i `logFiles` mają kształt elementów `services.json` i `logfiles.json`; `packageSources` i `deployments` jak w 4.3. Każda sekcja opcjonalna. Brak `schemaVersion` = 1. `schemaVersion` wyższy niż obsługiwany = profil odrzucony z komunikatem „zaktualizuj aplikację”.

### 4.5 Łączenie

- Ścieżka profilu: zmienna środowiskowa `SERVICESCHECKER_PROFILE` (niepusta) ma pierwszeństwo przed `settings.json.profilePath`.
- Klucz łączenia: usługi i źródła i wdrożenia — `name`; pliki logów — `filePath`; porównanie bez rozróżniania wielkości liter.
- Wynik = elementy profilu + elementy lokalne; lokalny element o kluczu profilowego zastępuje go w całości. Każdy element niesie pochodzenie: `Profile`, `Local`, `LocalOverride`.
- Niepoprawny wpis (brak pola wymaganego, zła wartość, duplikat klucza w tym samym pliku) jest odrzucany z błędem opisującym plik, wpis i powód; reszta działa.
- `from` wdrożenia rozwiązywane po połączeniu (wdrożenie lokalne może wskazywać źródło z profilu i odwrotnie).

### 4.6 Stan (`deploy-state.json`)

Na źródło: tożsamość ostatnio pobranej paczki, czas i identyfikator pobrania (`FetchId`), nowy przy każdym pobraniu, które podmienia folder; potwierdzenie wdrożenia jest z nim związane, także dla `wholeFolder`. Na wdrożenie: tożsamość ostatnio **udanie** wdrożonej paczki, czas, tożsamość paczki obecnej w instalacji z informacją, czy jej przebieg się udał (zapisywana z manifestem w 5.3 krok 8), manifest (lista ścieżek względnych plików wgranych przez ostatnią kopię), lista kopii zapasowych (każda: poprzednia tożsamość instalacji z informacją o sukcesie; status `oczekująca` od rejestracji do kroku 8 oraz po nieudanym cofnięciu, potem `pełna`). **Tożsamość paczki:** `newestFile` = nazwa pliku + rozmiar + czas modyfikacji; `newestFolder` = nazwa folderu + czas utworzenia + (z `inner`: nazwa i rozmiar pliku `inner`; bez `inner`: liczba plików i łączny rozmiar folderu); `wholeFolder` = brak tożsamości (zawsze traktowane jako nowe). Brak tożsamości po którejkolwiek stronie porównania = paczki różne (nigdy „aktualne” ani „już wdrożone”). Wyświetlana „wersja” = nazwa folderu albo pliku bez rozszerzenia. Uszkodzony albo brakujący plik stanu = stan pusty (bez pomijania wersji, bez sprzątania wg manifestu) i ostrzeżenie w dzienniku.

## 5. Zachowanie

### 5.1 Wczytywanie profilu
GUI wczytuje profil przy starcie i na przycisk „Odśwież profil”; proces MCP wczytuje konfigurację (profil + lokalne) na początku każdego wywołania narzędzia. Udane wczytanie nadpisuje `profile-cache.json`. Niedostępny plik (brak udziału, brak pliku, brak uprawnień), uszkodzony JSON albo nieobsługiwany `schemaVersion` → używana kopia podręczna (jeśli jest i pochodzi z tej samej ścieżki) ze stanem „nieaktualny, z <czas>”, albo brak profilu ze stanem „niedostępny: <powód>”; kopia podręczna nigdy nie jest nadpisywana złym profilem. Czas oczekiwania na udział ograniczony (domyślnie 10 s), żeby GUI nie zamarzało.

### 5.2 Pobieranie paczek (jedno źródło; „pobierz wszystko” = każde źródło niezależnie)
1. Walidacja wpisu i `packagesRoot`; `source` istnieje.
2. Wybór elementu wg `pick`, `pattern`, `orderBy`, `inner`; brak kandydatów = błąd „brak pasujących elementów w <source>”.
3. Tożsamość równa zapisanej i folder docelowy istnieje → wynik „aktualne”, bez kopiowania (chyba że `force`).
4. Praca w `packagesRoot\_staging\<unikalny>`: `copy` (plik albo folder rekursywnie) albo `extract` (ZIP; wpisy wychodzące poza katalog docelowy odrzucają całe archiwum).
5. Dopiero po pełnym sukcesie: tożsamość i `FetchId` źródła wyczyszczone w stanie (nieudany zapis = błąd, nic nie zmienione), stary `packagesRoot\<target>` zastąpiony nowym, zapis nowej tożsamości i nowego `FetchId`. Nieudana podmiana przywraca poprzedni wpis stanu.
6. Każdy błąd albo anulowanie: staging usunięty, stary wynik nietknięty, stan bez zmian. Niepowodzenie jednego źródła nie zatrzymuje pozostałych.

### 5.3 Wdrożenie
1. Blokada wdrożenia i jego źródła (5.6). Walidacja: `installDir` istnieje; folder źródła `from` istnieje (inaczej „najpierw pobierz <from>”); wszystkie `stopServices` istnieją; `postDeploy.command` istnieje; najnowsza kopia zapasowa nie jest `oczekująca` (inaczej „niedokończone wdrożenie: przywróć”). Błąd = nic nie zmienione.
2. Tożsamość źródła równa ostatnio udanie wdrożonej i instalacja nadal zawiera tę paczkę z udanego przebiegu → „już wdrożone”, usługi nietknięte (chyba że `force`).
3. Lista plików = pliki folderu źródła minus `excludeDirs`, `excludeFiles`, `compareFiles`; pusta lista → błąd „brak plików do wdrożenia”, nic nie zmienione.
4. Zatrzymanie usług w kolejności; przekroczony czas → zabicie procesów z `killOnStopTimeout` i dodatkowe 30 s; nadal działa albo brak listy → błąd: usługi zatrzymane w tym przebiegu zostają uruchomione z powrotem, pliki nietknięte. Brak uprawnień → błąd „wymagane uprawnienia administratora”, nic nie zmienione.
5. Kopia zapasowa w `packagesRoot\_backups\<wdrożenie>\<czas>\` (segment `<wdrożenie>` to bezpieczna nazwa wyprowadzona z `name`): pliki, które zostaną nadpisane, lista plików dodanych (także porównywanych, których brak w instalacji), pliki do usunięcia wg manifestu, poprzednia tożsamość instalacji i manifest; rejestrowana w stanie jako `oczekująca` przed pierwszym zapisem do instalacji. Poprzedni przebieg tej samej paczki padł w kroku 9 → nowa kopia nie powstaje, przebieg używa najnowszej (nadal opisuje stan sprzed nieudanej próby). Błąd tworzenia kopii → częściowa kopia usunięta, start usług, błąd, instalacja nietknięta.
6. Kopia plików (nadpisanie) i sprzątanie: do kopii zapasowej przenoszone są pliki z poprzedniego manifestu, których nie ma w paczce wcale (przed odjęciem wykluczeń) i które nie pasują do bieżących `excludeDirs`, `excludeFiles`, `compareFiles`; pliki spoza manifestu nie są dotykane. Nowy manifest = pliki skopiowane w tym kroku. Błąd w kroku 6–7 (plik zablokowany, brak miejsca) → automatyczne cofnięcie z kopii zapasowej, start usług, wynik „cofnięte: <powód>”. Nieudane cofnięcie → błąd z listą nieodtworzonych plików, usługi zostają zatrzymane, kopia zostaje `oczekująca`.
7. `compareFiles`: plik jest w instalacji i się różni → nie nadpisany, raport zawiera obie ścieżki i różnice (diff liniowy, przycięty); brak w instalacji → skopiowany (poza manifestem); identyczny → nic.
8. Manifest, tożsamość instalacji (jeszcze bez sukcesu) i kopia zapasowa jako `pełna` zapisane w stanie (pliki w instalacji odpowiadają już nowej paczce).
9. `postDeploy`: kod wyjścia ≠ 0 albo przekroczony czas (proces zabity) → **usługi zostają zatrzymane**, raport zawiera kod i ostatnie linie wyjścia, tożsamość NIE jest zapisana jako wdrożona (ponowne wdrożenie nie zostanie pominięte), kopia zapasowa dostępna do przywrócenia. Koniec ze statusem „błąd”.
10. Start usług w odwrotnej kolejności; usługa nie osiąga stanu Running w czasie → status „ostrzeżenie” z nazwą usługi.
11. `verifyEndpoints`; nieudany → status „ostrzeżenie” z adresem i ostatnią odpowiedzią. Bez automatycznego cofania.
12. Zapis tożsamości jako udanie wdrożonej; retencja: kopie `pełne` ponad `keepBackups` usunięte (najstarsze pierwsze); `oczekująca` nigdy.

### 5.4 Przywrócenie poprzedniej wersji
Na żądanie (UI albo MCP): blokada → zatrzymanie usług → przywrócenie plików nadpisanych, usunięcie dodanych, przywrócenie usuniętych z najnowszej kopii zapasowej, także `oczekującej` (brak pliku w kopii przerwanego przebiegu = plik nieruszony) → stan: tożsamość instalacji i manifest z kopii; udanie wdrożona = ta sama tylko, gdy jej przebieg się udał, inaczej brak → start usług i sprawdzenie jak w 5.3 → zużyta kopia usunięta. Brak kopii = błąd „brak kopii zapasowej”, nic nie zmienione.

### 5.5 Aktualizuj
Pobranie źródła `from` (5.2), potem wdrożenie (5.3). „Aktualne” + „już wdrożone” → wynik „brak zmian”, usługi nietknięte. `force` przekazywany do obu kroków. Blokady źródła i wdrożenia zajęte raz, na całość akcji.

### 5.6 Blokady
Operacje na tym samym źródle albo tym samym wdrożeniu wykluczają się między wszystkimi procesami ServicesCheckera użytkownika (GUI i `--mcp`). Druga operacja kończy się od razu błędem „operacja w toku: <nazwa>”, nie czeka. Blokada zwalniana także przy wyjątku i zamknięciu procesu.

### 5.7 Raport i dziennik
Każda operacja zwraca raport: status (`Success`, `NoChange`, `Warning`, `Failed`, `RolledBack`), kroki z czasem, różnice plików porównywanych, wyjście komendy, błędy. Raport jest dopisywany do `logs\operations-<yyyyMMdd>.log` (retencja 14 dni). Teksty raportu dla UI pochodzą z zasobów; MCP zwraca je po angielsku.

### 5.8 Serwer MCP (`ServicesChecker.exe --mcp`)
- Start bez inicjalizacji Avalonii; transport stdio; na stdout wyłącznie protokół MCP (diagnostyka na stderr i do dziennika). Nazwa serwera `servicechecker`, wersja = wersja aplikacji.
- Narzędzia (argumenty tylko nazwy z konfiguracji, nigdy ścieżki ani komendy):

| Narzędzie | Argumenty | Wynik |
|---|---|---|
| `get_status` | — | usługi i endpointy z połączonej listy ze stanem; źródła (pobrana wersja); wdrożenia (wdrożona i pobrana wersja, czy dostępna nowsza = pobrana ≠ wdrożona albo instalacja zawiera inną paczkę po nieudanym przebiegu; ze stanu, bez dostępu do udziału); pliki logów z połączonej listy z pochodzeniem (bez treści); stan profilu |
| `start_service` / `stop_service` | `name` | stan usługi po operacji; tylko usługi Windows z połączonej listy; usługa z `stopServices` wdrożenia w trakcie operacji → „operacja w toku: <wdrożenie>” |
| `fetch_packages` | `names?` (brak = wszystkie), `force?` | raport na źródło |
| `deploy` | `name`, `force?` | raport (5.3) |
| `update` | `name`, `force?` | raport (5.5) |
| `rollback` | `name` | raport (5.4) |

- Nazwa spoza konfiguracji → błąd narzędzia z listą dostępnych nazw, nic nie wykonane. Narzędzia zmieniające stan oznaczone jako destrukcyjne (adnotacje MCP). Postęp długich operacji przez powiadomienia o postępie, gdy klient poda token.
- Uprawnienia: proces dziedziczy uprawnienia klienta (Claude Code); brak uprawnień = czytelny błąd narzędzia.
- Każde wywołanie narzędzia (nazwa, argumenty, status) trafia do dziennika operacji. Procesy potomne (komenda po wdrożeniu) nie dziedziczą wejścia ani wyjścia protokołu. Klient zamyka wejście w trakcie operacji → nowe wywołania odrzucane, trwająca operacja kończy się przed wyjściem procesu.

### 5.9 UI
- **Zakładka „Packages”:** sekcja źródeł (nazwa, pochodzenie, źródło, pobrana wersja, stan; „Pobierz”, „Pobierz wszystko”, anulowanie) i sekcja wdrożeń (nazwa, pochodzenie, katalog instalacji, wdrożona wersja, pobrana wersja, wskaźnik nowszej; „Aktualizuj”, „Wdróż”, „Przywróć”, opcja „wymuś”). Akcje zatrzymujące usługi wymagają potwierdzenia z listą usług. Panel raportu ostatniej operacji (kroki, różnice, wyjście komendy, błędy). Trwająca operacja blokuje przyciski swojego elementu. Stan pusty z instrukcją, gdy brak wpisów; komunikat, gdy `packagesRoot` nieustawiony; błędy konfiguracji (odrzucone wpisy) widoczne.
- **Zakładka „Configuration”:** ścieżka profilu (pole wyłączone z informacją, gdy ustawiona jest zmienna), stan profilu (wczytany / z kopii z czasem / niedostępny z powodem), „Odśwież profil”; `packagesRoot`; tryb Dockera. Na listach usług i logów elementy z profilu oznaczone i bez edycji i usuwania; dodanie lokalnego o tej samej nazwie tworzy nadpisanie.
- Wszystkie nowe teksty przez zasoby `.resx` (angielski).

### 5.10 Docker opcjonalny
`disabled`: elementy Dockera (kontenery na liście usług, sekcja Dockera w statystykach) ukryte, aplikacja nie wywołuje `docker`. `auto`: jak `disabled`, gdy polecenie `docker` jest niedostępne; inaczej jak `enabled`. `enabled`: elementy widoczne; gdy demon nie odpowiada, w miejscu listy kontenerów komunikat „Docker nie działa” zamiast pustej listy. Zmiana trybu działa bez restartu.

### 5.11 Autoaktualizacja ServicesCheckera
Skrypt aktualizacji pomija wszystkie pliki z listy chronionej (4.1) i katalog `logs`. Gdy działa inny proces tego samego exe (np. `--mcp`), aktualizacja nie startuje, a UI pokazuje komunikat z PID i prośbą o zamknięcie sesji klienta MCP.

### 5.12 CI
Nowy workflow: restore, build, testy na `windows-latest` dla pushy na `develop` i `feat/**` oraz pull requestów; bez publikacji i bez tagów. `release.yml` bez zmian.

## 6. Kryteria akceptacji z „co gdy”

Każde kryterium i każde „co gdy” ma test E2E w kroku scenariuszy (prawdziwy system plików, prawdziwe archiwa, prawdziwy proces `--mcp`; usługi Windows przez testową usługę albo atrapę procesu, gdzie wymagane są uprawnienia).

- **AC1 Profil.** Z profilem wskazanym polem albo zmienną GUI i MCP widzą połączone cztery listy z pochodzeniem; elementy profilu tylko do odczytu; lokalny o tej samej nazwie wygrywa.
  - co gdy ustawione są pole i zmienna → wygrywa zmienna, UI to pokazuje;
  - co gdy plik profilu niedostępny → kopia podręczna z czasem i ostrzeżeniem; bez kopii → tylko lokalne i ostrzeżenie;
  - co gdy profil uszkodzony albo w nowszej wersji schematu → jak niedostępny, kopia nienadpisana, powód w stanie;
  - co gdy wpis niepoprawny albo zdublowany → odrzucony z błędem, reszta działa;
  - co gdy `settings.json` sprzed SC-1 → działa z wartościami domyślnymi, istniejące ustawienia zachowane.
- **AC2 Pobieranie.** Każdy tryb wyboru i akcji daje w `packagesRoot\<target>` oczekiwaną zawartość; poprzedni wynik zastąpiony dopiero po sukcesie.
  - co gdy udział niedostępny → błąd z katalogiem, poprzedni wynik nietknięty, inne źródła pobrane;
  - co gdy brak pasujących elementów (pusty katalog) → błąd, poprzedni wynik nietknięty;
  - co gdy ZIP uszkodzony albo z wpisem wychodzącym poza katalog → błąd, staging usunięty, poprzedni wynik nietknięty;
  - co gdy anulowanie w połowie → jak wyżej;
  - co gdy paczka już pobrana → „aktualne” bez kopiowania; `force` pobiera ponownie;
  - co gdy `packagesRoot` nieustawiony albo `target` niepoprawny → operacja zablokowana z komunikatem.
- **AC3 Wdrożenie.** Pliki paczki (bez wykluczeń) w instalacji, usługi zatrzymane i uruchomione w kolejności, komenda wykonana, endpointy sprawdzone, status `Success`, kopia zapasowa i manifest zapisane.
  - co gdy usługa z listy nie istnieje albo brak uprawnień → błąd przed jakąkolwiek zmianą;
  - co gdy usługa nie zatrzymuje się → zabicie procesów z listy; bez listy albo bez skutku → błąd, usługi przywrócone, pliki nietknięte;
  - co gdy kopiowanie pada w połowie (plik zablokowany) → automatyczne cofnięcie, usługi uruchomione, status `RolledBack`;
  - co gdy komenda po wdrożeniu zwraca błąd albo przekracza czas → usługi zatrzymane, wyjście w raporcie, wersja nieoznaczona jako wdrożona, przywrócenie możliwe;
  - co gdy plik porównywany się różni → nienadpisany, różnice w raporcie; brak w instalacji → skopiowany;
  - co gdy ta sama paczka już wdrożona → `NoChange` bez dotykania usług; `force` wdraża;
  - co gdy źródło nie było pobrane → błąd „najpierw pobierz”;
  - co gdy usługa nie startuje albo endpoint nie odpowiada → `Warning` z nazwą, bez cofania;
  - co gdy z paczki zniknął plik wgrany poprzednio → przeniesiony do kopii zapasowej; plik lokalny spoza manifestu nietknięty;
  - co gdy kopii zapasowych jest więcej niż `keepBackups` → najstarsze usunięte;
  - co gdy plik stanu jest uszkodzony → wdrożenie bez pomijania wersji i bez sprzątania, ostrzeżenie;
  - co gdy plik z poprzedniego manifestu dopisano potem do wykluczeń albo porównywanych → nietknięty;
  - co gdy po wykluczeniach nie zostaje żaden plik → błąd przed zatrzymaniem usług;
  - co gdy nie uda się kopia zapasowa → błąd, instalacja nietknięta, usługi uruchomione; nie uda się automatyczne cofnięcie → błąd z listą plików, usługi zatrzymane, kolejne wdrożenie odmawia do przywrócenia;
  - co gdy proces zginie w trakcie kopiowania → kolejne wdrożenie odmawia, przywrócenie odtwarza stan sprzed wdrożenia;
  - co gdy po nieudanej komendzie ponowne wdrożenie tej samej paczki się uda → przywrócenie wraca do wersji sprzed pierwszej próby.
- **AC4 Przywrócenie.** Instalacja wraca do stanu sprzed ostatniego wdrożenia (pliki nadpisane, dodane i usunięte, także porównywane skopiowane z braku), usługi uruchomione, stan wskazuje poprzednią wersję.
  - co gdy brak kopii zapasowej → błąd, nic nie zmienione.
- **AC5 Aktualizuj.** Nowa paczka na udziale → pobrana i wdrożona jedną akcją.
  - co gdy nic nowego → `NoChange`, usługi nietknięte.
- **AC6 Blokady.** Równoległe wdrożenie albo pobranie tego samego elementu z GUI i MCP → druga operacja od razu odrzucona „operacja w toku”; po zakończeniu pierwszej druga może ruszyć.
  - co gdy proces z blokadą zginie → blokada zwolniona.
- **AC7 MCP.** Klient MCP uruchamia `ServicesChecker.exe --mcp`, dostaje listę siedmiu narzędzi i wykonuje je na konfiguracji z 4.5 przy zamkniętym GUI; stdout zawiera wyłącznie komunikaty protokołu.
  - co gdy nazwa spoza konfiguracji → błąd z listą dostępnych, nic nie wykonane;
  - co gdy brak jakiejkolwiek konfiguracji → puste listy i czytelny komunikat;
  - co gdy brak uprawnień do usługi → błąd narzędzia z powodem;
  - co gdy komenda po wdrożeniu pisze na wyjście albo czyta wejście → stdout protokołu czysty, następne żądanie obsłużone;
  - co gdy klient kończy sesję w trakcie operacji → operacja dokończona, stan spójny.
- **AC8 UI.** Zakładka „Packages” i rozszerzona „Configuration” pokazują stany z 5.9 (dane, pusty, błąd konfiguracji, trwająca operacja, raport), w motywie jasnym i ciemnym; akcje zatrzymujące usługi pytają o potwierdzenie.
- **AC9 Docker.** `disabled` i `auto` bez Dockera → brak elementów Dockera i brak wywołań `docker`; `enabled` (albo `auto` z Dockerem) przy niedziałającym demonie → komunikat zamiast pustej listy.
- **AC10 Autoaktualizacja.** Po aktualizacji ServicesCheckera pliki z 4.1 i katalog `logs` są nietknięte.
  - co gdy działa proces `--mcp` → aktualizacja nie startuje, komunikat z PID.
- **AC11 CI.** Push na `develop` i `feat/**` uruchamia build i testy bez publikacji.
- **AC12 Czystość.** Diff gałęzi nie zawiera danych konkretnej organizacji (sprawdzenie listą nazw trzymaną poza repo).

## 7. Bezpieczeństwo i ograniczenia
- Profil może zawierać `postDeploy.command`, czyli komendę wykonywaną na maszynie użytkownika: profil jest zaufany jak skrypt. README ostrzega, że ścieżka profilu musi wskazywać miejsce zapisywalne tylko przez zaufane osoby; UI pokazuje komendę w potwierdzeniu wdrożenia.
- MCP nie przyjmuje ścieżek, komend ani nazw spoza konfiguracji; nie ma narzędzia „uruchom komendę” ani „zabij proces”.
- Aplikacja zostaje `asInvoker`; operacje na usługach bez uprawnień kończą się czytelnym błędem, nie wyjątkiem.
- Archiwa: ochrona przed wpisami wychodzącymi poza katalog docelowy.

## 8. Zostawione budującemu
Nazwy klas i interfejsów, podział na projekty (dozwolony nowy projekt biblioteki dla MCP i operacji), format dziennika, wygląd sekcji w zakładkach w ramach istniejącego stylu, implementacja blokad między procesami (np. plik blokady otwarty na wyłączność; nie nazwany mutex, który ma powinowactwo do wątku, a operacje są asynchroniczne), mechanizm diffu liniowego, sposób wykrycia polecenia `docker`.
