# Backlog – poza MVP

Rzeczy świadomie odłożone. Nie trafiają do etapów, dopóki nie zapadnie decyzja w `DECISIONS.md`.

| # | Temat | Opis | Skąd |
|---|---|---|---|
| 1 | Zewnętrzni dostawcy tożsamości | Microsoft Entra ID (i ew. AD/LDAP) jako dostawca w Keycloak: rejestracja aplikacji, skrypt `kcadm`, mapowanie ról. API się nie zmienia. | D-01 |
| 2 | Audyt zdarzeń bezpieczeństwa | Rejestrowanie nieudanych autoryzacji, prób dostępu bez uprawnień itp. – niezależnie od transakcji biznesowych (operacja odrzucona przed jej rozpoczęciem). | notatki z poprzedniego repo |
| 3 | Rozdzielenie uprawnień w bazie | Osobny użytkownik do migracji (DDL) i runtime API (tylko DML, bez `TRUNCATE`, bez wyłączania triggerów); odebranie `UPDATE`/`DELETE` na tabelach append-only; ew. row-level security. | notatki z poprzedniego repo |
| 4 | Handlery (`notify`) | „Zrestartuj usługę, gdy zmienił się plik” – podstawowy wzorzec Ansible, wymaga nowego modelu w wersji. | przegląd projektu |
| 5 | Porównanie wersji (diff) | Widok różnic między wersjami; zamrożony YAML już to umożliwia. | `architecture.md` §6 |
| 6 | Wycofanie wersji z recenzji przez autora | Dziś autor czeka na odrzucenie. | przegląd projektu |
| 7 | Szkic autora z wyłączonym kontem | Szkic wersji 1 blokuje playbook (zostaje archiwizacja). Reguła przejęcia lub usunięcia przez Admina. | przegląd projektu |
| 8 | `offline_access` w rolach domyślnych | Klienci nie potrzebują tokenów offline – do zdjęcia przy przeglądzie bezpieczeństwa. | weryfikacja B0 (próba 1) |
| 9 | Snapshot inventory | Gdyby APM miał dokumentować infrastrukturę: import inventory i zapis składu grup przy wysłaniu do recenzji. | D-09 |
| 10 | Wiele playów, role, `include`/`import`, zmienne | Rozszerzenia edytora poza MVP. | `project-overview.md` |
| 11 | Wdrożenie produkcyjne | TLS, `kc.sh start` ze stałym hostem, sekrety, paczka migracji, kopie zapasowe (`deployment.md`). | `docker.md` §9 |
| 12 | Obraz tooling dla arm64 | Obraz tooling jest budowany na sztywno dla `linux-x64` (`-r linux-x64` w `tooling.Dockerfile`) – brak wsparcia arm64 / Apple Silicon. | `PROGRESS.md` #5 (B0), audyt 2026-11-29 |
| 13 | Nazwy w dzienniku audytu | `AuditEvent` ma tylko id playbooka i wersji, więc wiersze pokazują skrócone id. Dodać nazwę playbooka, numer wersji i informację, że wersja została usunięta. Wymaga zmiany kontraktu (G4). | `PROGRESS.md` #40 (F6), decyzja autora 2026-12-28 |
