# DEVELOPMENT_GUIDE — ghid de dezvoltare

## Cerințe

- .NET SDK 10 (`dotnet --list-sdks`), Docker (PostgreSQL de dezvoltare și testele).
- Opțional: Python 3 cu `dbfread`, `olefile` pentru scripturile de analiză a bazelor 1C (`scripts/analysis`).

## Dependențe

Pachetele NuGet se restaurează automat la `dotnet build`. Nu există dependențe npm/pip pentru aplicație.

## Baza de date de dezvoltare

```bash
./scripts/dev-db.sh        # containerul ce-postgres (postgres:17-alpine) pe 127.0.0.1:5433 + config/appsettings.Development.json
```
- Fișierul `config/appsettings.Development.json` este ignorat de git și conține parola: nu se copiază în documentație.
- Alternativ: variabila `CE_CONNECTION` sau `appsettings.json` lângă executabil (model `config/appsettings.example.json`).
- Datele reale (importurile 1C) se pun **doar** în baza de dezvoltare sau în bazele temporare ale testelor; sursele 1C se deschid doar pentru citire.

## Pornirea aplicației

```bash
dotnet run --project frontend/CE.Desktop
```
La prima pornire pe o bază goală se creează administratorul. Migrările se aplică automat.

## Teste

```bash
dotnet test ContabilitateEnterprise.sln                       # toate (PostgreSQL temporar prin Testcontainers)
dotnet test backend/tests/CE.Tests --filter "FullyQualifiedName~EntityMatchingTests"
CE_GRISTEFAUTO_DOCS=/cale/la/pdf-uri dotnet test backend/tests/CE.Tests --filter "FullyQualifiedName~PdfImportTests"
```
- Testele pe date reale (import 1C, Gristefauto) rulează doar dacă `../contabilitate 2012/` există lângă folderul proiectului; altfel se opresc singure.
- Capturile de ecran ale testelor UI: `frontend/CE.Desktop.Tests/bin/Debug/net10.0/screens/` → se copiază în `docs/screenshots/`.

## Executabile

```bash
./scripts/publish.sh                 # Windows + Linux în dist/
./scripts/package-windows.sh         # pachetul Windows cu PostgreSQL inclus (descarcă arhiva oficială EDB, verifică SHA-256)
```

## Module noi

1. Modelul și regulile pure în `CE.Platform` (fără acces la bază) — se testează unitar.
2. Contractul (interfața, DTO) în `CE.Application`.
3. Implementarea în `CE.Infrastructure/<Modul>/` cu Dapper; dreptul (`session.Demand(Permissions.X)`) și accesul la firmă (`Access.EnsureCompanyAsync`) la începutul fiecărei metode; auditul (`Audit.WriteAsync`) pentru orice modificare.
4. Înregistrarea în `frontend/CE.Desktop/Services/AppServices.cs`, interfața în `Views/`, meniul în `MainWindow.cs` (ordinea 1C).
5. Test de integrare în `backend/tests/CE.Tests` (bază nouă per test) și, pentru ecrane, în `frontend/CE.Desktop.Tests`.
6. Documentația: `docs/DECISIONS.md` (decizie nouă, de la D-091), `docs/project-continuity/CHANGELOG.md`, `PROJECT_STATUS.md`.

## Migrații în siguranță

- Script nou `migrations/NNNN_descriere.sql`; un script aplicat **nu se modifică** (runner-ul verifică suma SHA-256 și refuză pornirea).
- Fiecare script rulează în tranzacția lui. Preferați adăugările (`create table`, `add column`, indexuri).
- Interzis fără acordul explicit al utilizatorului: `drop`, `delete`, `truncate`, `update` în masă pe date existente, recrearea bazei.
- Înainte de o migrare pe baza de lucru: `pg_dump -Fc` (copie), apoi rularea aplicației; verificați `core.schema_migration`.
- Descrieți scriptul în `migrations/README.md`.
