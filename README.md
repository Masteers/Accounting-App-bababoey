# Contabilitate_Enterprise

Sistem de contabilitate–ERP inspirat din arhitectura și experiența de utilizare a **1C:Предприятие 7.7** (configurația moldovenească de contabilitate folosită în `../contabilitate 2012`), reconstruit pe tehnologii moderne.

**Stare:** contabilitate completă în stilul 1C:Предприятие 7.7 — mai multe firme (duplicare, regim fiscal), documente pe module cu jurnale separate, facturi cu TVA pe cote, stocuri, bancă, casă, mijloace fixe, salarii, închidere, rapoarte; **declarații fiscale** TVA12, VEN12 (cu anexele 1D–2.1D, 4D, 6D–8D, 10D), IPC21, IRM19, IALS21, IU17, ISAPTI17 cu calendar fiscal; server MCP doar-citire; import complet din 1C 7.7; executabile Windows/Linux — pe Windows și un pachet complet cu PostgreSQL inclus, care merge doar prin `ContabilitateEnterprise.exe` (vezi `docs/INSTALARE.md`).

**Instalare pentru utilizatori:** vezi [`docs/INSTALARE.md`](docs/INSTALARE.md). **Ghid de utilizare:** [`docs/DOCUMENTATION.md`](docs/DOCUMENTATION.md). **Teste:** [`docs/TEST_REPORT.md`](docs/TEST_REPORT.md). **Declarații:** [`docs/TAX_DECLARATIONS.md`](docs/TAX_DECLARATIONS.md). **TVA:** [`docs/VAT_RULES.md`](docs/VAT_RULES.md). **Reguli contabile:** [`docs/ACCOUNTING_RULES.md`](docs/ACCOUNTING_RULES.md). **MCP:** [`docs/MCP_RESEARCH.md`](docs/MCP_RESEARCH.md), [`docs/MCP_SECURITY.md`](docs/MCP_SECURITY.md). Executabilele: `./scripts/publish.sh` → `dist/`.

## Structura

| Folder | Conținut |
|---|---|
| `docs/` | DOCUMENTATION (ghid), TEST_REPORT, RESEARCH, ARCHITECTURE, DATABASE_SCHEMA, IMPLEMENTATION_PLAN, DECISIONS, QUESTIONS, PROGRESS, SOURCES, INSTALARE |
| `research/metadata/` | Metadatele extrase din configurația 1C 7.7 (constante, nomenclatoare, documente, jurnale, enumerări, rapoarte, plan de conturi, subconto, harta postărilor) |
| `research/companies/` | Inventarul bazelor și companiilor — **date confidențiale** |
| `scripts/analysis/` | Scripturi read-only de analiză a bazelor 1C 7.7 |
| `migrations/` | Migrările SQL (aplicate automat la pornire) |
| `backend/` | CE.Platform, CE.Application, CE.Infrastructure + teste de integrare |
| `frontend/` | CE.Desktop (Avalonia, MDI) + teste UI headless |
| `dist/` | Executabilele publicate (ignorat de git; se generează cu `scripts/publish.sh`) |
| `docs/screenshots/` | Capturi de ecran generate de testele UI (date de test) |
| `database/`, `modules/`, `accounting/`, `reports/` | Rezervate pentru etapele următoare |
| `tests/`, `config/`, `assets/` | Teste, configurări, resurse UI |

## Surse
Sursele originale (`../contabilitate 2012/`) sunt **read-only** și nu sunt modificate. Vezi `docs/SOURCES.md`.

## Cerințe
- .NET SDK 10, Docker (pentru PostgreSQL de dezvoltare și pentru teste).

## Pornire (dezvoltare)
```bash
./scripts/dev-db.sh                      # PostgreSQL 17 în containerul ce-postgres, port 127.0.0.1:5433
dotnet run --project frontend/CE.Desktop # la prima pornire se creează administratorul
```
Server MCP (doar citire, pentru instrumente AI): `ContabilitateEnterprise --mcp --as <login>`.

Conexiunea se poate da și prin variabila `CE_CONNECTION` sau `appsettings.json` lângă executabil (model: `config/appsettings.example.json`).

## Teste
```bash
dotnet test ContabilitateEnterprise.sln  # pornește automat un PostgreSQL temporar prin Testcontainers
```

## Rularea scripturilor de analiză
```bash
python3 -m venv .venv && .venv/bin/pip install dbfread olefile
.venv/bin/python -I scripts/analysis/extract_md.py "../contabilitate 2012/baza_curata - Copy2018 - Copy/1Cv7.MD" research/metadata
.venv/bin/python -I scripts/analysis/inventory_bases.py "../contabilitate 2012" research/companies/bases_inventory.json research/companies/bases_inventory.md
```
