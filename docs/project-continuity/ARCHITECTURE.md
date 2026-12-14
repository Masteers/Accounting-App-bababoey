# ARCHITECTURE — arhitectura (rezumat de continuitate)

Documentul detaliat rămâne `docs/ARCHITECTURE.md` și `docs/DATABASE_SCHEMA.md`; aici este harta pentru reluarea lucrului.

## Tehnologii

| Strat | Tehnologie | Versiune (din proiect) |
|---|---|---|
| Limbaj / runtime | C# / .NET | `net10.0` (`Directory.Build.props`); pe Windows `net10.0-windows10.0.19041.0` pentru OCR |
| Interfață | Avalonia (desktop, MDI, temă clasică Windows) | 11.3.23, DataGrid 11.3.13 |
| Bază de date | PostgreSQL | 17 (container `postgres:17-alpine` în dezvoltare; Testcontainers în teste) |
| Acces la date | Npgsql + Dapper (SQL scris de mână, fără ORM) | Npgsql 11.0.0, Dapper 2.1.100 |
| PDF | PdfPig (text cu poziții), Docnet.Core / PDFium (randare) | 0.1.16, 2.6.0 |
| OCR | `Windows.Media.Ocr` (doar Windows) | — |
| Teste | xUnit, Testcontainers.PostgreSql, Avalonia.Headless.XUnit | 2.9.3, 4.17.0, 11.3.23 |

## Structura

```
backend/src/CE.Platform        model și reguli pure: documente, conturi, cataloage, TVA, declarații (TaxForms), PDF (model),
                               Matching (identificare firme/articole, clasificare bancară — 14.12.2026)
backend/src/CE.Application     contracte (interfețe de servicii, DTO): I…Service, rapoarte, import, declarații, duplicate
backend/src/CE.Infrastructure  implementări PostgreSQL: Db (Database, MigrationRunner), Services (firme, utilizatori, acces),
                               Accounting, Catalogs (+ DuplicateAuditService), BankCash, Stock, Vat, Assets, Payroll, Closing,
                               Tax (declarații), Import (OneC77Importer, DbfReader), PdfImport, Mcp
frontend/CE.Desktop            Avalonia: MainWindow (meniul 1C), Mdi (ferestre interioare), Views (liste, formulare, rapoarte),
                               Services (AppServices = compoziția serviciilor, AppConfig, LocalDatabase, Cli)
backend/tests/CE.Tests         teste de integrare pe PostgreSQL real (o bază nouă per test)
frontend/CE.Desktop.Tests      teste de interfață headless + capturi (docs/screenshots)
migrations/                    0001 … 0023 *.sql, încorporate în CE.Infrastructure, aplicate automat la pornire
```

Nu există API HTTP: aplicația desktop apelează direct serviciile (interfețele din `CE.Application`), iar acestea vorbesc cu PostgreSQL.
„API-urile” sunt interfețele `I…Service` și serverul **MCP** doar-citire (`--mcp --as <login>`), plus modul linie de comandă
(`--import-1c`, `--setup-company`).

## Baza de date (schema implementată)

| Schema | Conținut |
|---|---|
| `core` (11 tabele) | firme, utilizatori, roluri, acces utilizator–firmă, setări periodice ale firmei, perioade, numerotare, valute, migrări |
| `acc` (7) | tipuri de subconto, șablonul planului de conturi, planul firmei, `acc.entry` (înregistrări Dt/Ct, 3 subconto pe parte), rulaje lunare, structura rapoartelor |
| `ref` (10 + 1 nou) | `ref.analytic` (toate elementele de nomenclator) + atribute: counterparty, contract, bank_account, employee, item, vat_rate, accountable, fixed_asset …; **nou**: `ref.counterparty_iban` |
| `doc` (13) | `doc.document` (antet comun: firmă, tip, număr, dată, stare, total, `external_ref`, `source_type`, `copied_from_id`) + tabele pe tip (stoc, bancă, casă, ordin de plată, salarii, mijloace fixe, închidere, operații manuale) |
| `imp` (2) | `imp.pdf_import` (PDF-ul original bytea, SHA-256 unic pe firmă, starea, recunoașterea și verificările în jsonb), `imp.pdf_import_document` (legătura cu documentele create) |
| `tax` (1) | `tax.declaration` (versiuni, stări, valorile boxelor și anexele în jsonb) |
| `audit` (1) | `audit.log` append-only (trigger-e interzic UPDATE/DELETE/TRUNCATE) |

Integritate: chei externe peste tot, trigger-e care interzic modificarea documentelor contabilizate și a perioadelor închise,
`acc.apply_document_turnover` ține rulajele, verificarea echilibrului Dt = Ct la contabilizare, sume `numeric(18,2)` (niciodată float).

## Fluxuri importante

1. **Pornire**: `AppConfig` (CE_CONNECTION → appsettings.json lângă exe → profilul utilizatorului → `config/appsettings.Development.json` din folderele părinte) → `MigrationRunner` → primul administrator → login → firma curentă.
2. **Document**: formular → serviciul tipului (validare, numerotare) → `doc.document` + tabela tipului → contabilizare (`PostingService`): înregistrări + rulaje, într-o tranzacție; anularea le șterge prin trigger-e controlate.
3. **Import 1C 7.7**: `DbfReader` citește DBF-urile (doar citire) → firmă nouă → plan, nomenclatoare, documente cu înregistrări → reconciliere cu rulajele din 1C.
4. **Import PDF**: încărcare (categorie + SHA-256) → recunoaștere (`PdfRecognizer` + parseri) → verificare (`PdfImportVerifier`) → previzualizare în tranzacție anulată (`PdfDocumentBuilder`) → creare ciorne → contabilizare cu drept separat.
5. **Identificarea entităților (nou)**: `PartyMatcher` / `ItemMatcher` (CE.Platform.Matching) folosite de `PdfDocumentBuilder`; `BankOperationClassifier` folosit de parserii de extrase.
6. **Declarații**: `TaxDeclarationService.GenerateAsync` (din contabilitate) → formule oficiale → verificări → versiuni înghețate → stări.
