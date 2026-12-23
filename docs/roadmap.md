# Roadmapa ServicesChecker

Jedyny tracker projektu: każdy wiersz ma ID `SC-<n>`, a jego aktualizacja (start, plan, merge, zamknięcie) jest zapisem w trackerze. Gałąź integracyjna `develop`; `main` = wydanie.

| ID | Temat | Status | Gałąź | Dokumenty | Uwagi |
|---|---|---|---|---|---|
| SC-1 | Pobieranie paczek, wdrożenia, profil konfiguracji, serwer MCP, Docker opcjonalny | gotowe: odebrane 2026-12-23, scalone do `develop` z poprawką z odbioru (sprawdzanie aktualizacji przy starcie i co 4 h); wydanie na `main` osobno | `feat/sc-1-funkcje-konfigurowalne`, `feat/sc-1-odstep-aktualizacji` | spec `docs/superpowers/specs/2026-12-16-sc-1-funkcje-konfigurowalne-design.md`, plan `docs/superpowers/plans/2026-12-16-sc-1-funkcje-konfigurowalne.md`, plan-review `docs/superpowers/reviews/2026-12-17-sc-1-plan-review.md`, bramka `docs/superpowers/reviews/2026-12-16-sc-1-funkcje-konfigurowalne-gate.md`, scenariusze `docs/superpowers/reviews/2026-12-22-SC-1-scenariusze.md` | funkcje ogólne sterowane konfiguracją; poprawka z odbioru: sprawdzanie co minutę wyczerpywało limit 60 zapytań/h API GitHuba na adres IP |
| SC-2 | Rejestr własnych skryptów uruchamianych z UI | pomysł | — | — | katalog skryptów, lista pod skrótem, uruchamianie z aplikacji |
| SC-3 | Lokalizacja istniejących ekranów | pomysł | — | — | przeniesienie tekstów starych zakładek do zasobów `.resx` |
| SC-4 | Edytor źródeł paczek i wdrożeń w UI | pomysł | — | — | w SC-1 edycja w `packages.json` i profilu |
| SC-5 | `CLAUDE.md` repo zgodny z kodem po SC-1 | zamknięte: scalone do `develop` (2026-12-23) | `feat/sc-5-claude-md` (usunięta po scaleniu) | `CLAUDE.md` | sama dokumentacja: .NET 10, `TreatWarningsAsErrors`, bez liczb testów, projekt MCP, paczki, wdrożenia, profil, Docker opcjonalny, CI i wydania; konfiguracja dla użytkownika tylko w `README.md` |
| SC-6 | Motyw System podąża za Windows | zamknięte: scalone do `develop` (2026-12-23) | `feat/sc-6-motyw-systemowy` (usunięta po scaleniu) | — | zapisany `System` był pokazywany jako ciemny; przycisk w nagłówku zostaje przełącznikiem Jasny/Ciemny (decyzja Tomka), z `System` przełącza na przeciwny do widocznego |
| SC-7 | Usunięcie nieużywanych interwałów odświeżania z `AppSettings` | zamknięte: scalone do `develop` (2026-12-23) | `feat/sc-7-interwaly-odswiezania` (usunięta po scaleniu) | — | `ServiceRefreshIntervalSeconds` i `StatisticsRefreshIntervalSeconds` nikt nie czytał (zakładki mają interwały w kodzie); stary `settings.json` z tymi kluczami wczytuje się dalej, a przy zapisie klucze znikają |
