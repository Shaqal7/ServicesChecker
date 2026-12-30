# SC-11: czekanie na koniec procesu zatrzymanej usługi, review

Recenzent: `reviewer` (Codex: not run, brak codex CLI na tym komputerze). Zakres: `develop...58d6d6b`.

| # | Waga | Znalezisko | Rozstrzygnięcie |
|---|---|---|---|
| 1 | important | `Stop()` zatrzymuje też usługi zależne, a ich procesy nie były śledzone | potwierdzone testem na prawdziwych usługach w CI, naprawione |
| 1a | important (starsze) | usługa zatrzymana jako zależna wyglądała na zatrzymaną przed przebiegiem i po błędzie nie była uruchamiana | naprawione: stan usług czytany przed pierwszym zatrzymaniem |
| 2 | hipoteza | procesu usługi na innym koncie nie da się otworzyć | obalone: test CI z kontem NetworkService przechodzi |
| 3 | minor | README i opis interfejsu pomijały wyjątki | naprawione |
| 4 | minor | nieaktualny komentarz w `McpToolOptions` | naprawione |

Wąskie ponowne review `d2ddaa0`: 1 bloker (zwolnione obiekty usług zależnych psuły późniejsze `Stop()`; to samo wykryło CI), naprawiony w `bdbae76` i potwierdzony testami na prawdziwych usługach w CI; README uzupełnione o wszystkie wyjątki.

Znane granice: nie czekamy na proces współdzielony przez kilka usług, na proces, którego nie wolno otworzyć, ani na proces usługi zatrzymanej poza aplikacją tuż przed wdrożeniem.
