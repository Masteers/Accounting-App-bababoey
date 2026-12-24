# CHANGELOG

Modificările de la reluarea pe noul mediu (14.12.2026) sunt descrise complet. Istoricul anterior este doar cel verificabil
în git (`../Contabilitate_Enterprise/.git` și GitHub) și în `docs/PROGRESS.md` / `docs/DECISIONS.md` — nimic nu este reconstituit din memorie.

## 2026-12-24 — Firme-arhivă Divas și DR Media (D-095)

La decizia contabilului, istoricul vechi s-a importat ca firme-arhivă separate: „Divas SRL — arhivă 1C 2017–2023” (2 017 documente) și „DR Media Plus SRL — arhivă 1C 2015–2019” (1 026 documente), ambele cu 0 documente eșuate, reconciliere OK și perioadele închise până la ultimul document. Backup înainte: `../backups/contabilitate_inainte_arhive_divas_drmedia_20261224_0739.dump` (verificat cu `pg_restore --list`).

| Fișier | Motiv | Rezultat |
|---|---|---|
| `migrations/0024_company_archive.sql` (nou) | coloana `core.company.archive_of`; indexul unic al codului fiscal exclude arhivele (doar adăugări) | aplicată pe baza principală |
| `OneC77Importer.cs`, `ImportContracts.cs`, `Cli.cs` | `ImportOptions.ArchiveOfFiscalCode` / `--archive-of`: verificarea codului fiscal, denumirea arhivei, închiderea perioadelor | ambele arhive importate |
| `CompanyService.cs` | verificarea codului fiscal duplicat ignoră firmele-arhivă | — |
| `backend/tests/CE.Tests/ArchiveCompaniesTests.cs` (nou) | importul ca arhivă, refuzul fără opțiune și al unei baze străine, perioade închise, izolare, continuitatea soldurilor | 2/2 |

## 2026-12-24 — Importul celor 19 firme din 1C 2019 (D-094)

**Baza principală** (`ce-postgres`): backup înainte (`../backups/contabilitate_inainte_import_1c2019_20261224_0104.dump`, verificat cu `pg_restore --list`); migrările 0020–0023 aplicate la prima pornire (doar adăugări); 18 firme importate prin `--import-1c` (Alexcon era deja importată, identică cu sursa: nereimportată); rechizitele goale ale Alexcon și 15 IBAN-uri ale conturilor firmelor completate din datele 1C, cu audit; `ANALYZE` după importul masiv. Total: 19 firme, 60 470 documente, 225 342 înregistrări — reconciliere OK la toate.

| Fișier | Motiv | Rezultat |
|---|---|---|
| `backend/src/CE.Infrastructure/Import/OneC77Importer.cs` | rechizitele complete ale firmei; IBAN-ul din denumirea „Банки”; elementele marcate pentru ștergere în 1C refuzau 38 de documente (Academia Piticilor); forma juridică din denumire; avertismente pentru contradicții | 19/19 importuri fără documente eșuate |
| `backend/tests/CE.Tests/Companies1C2019Tests.cs` (nou) | importul de probă al fiecărei baze alese + VEN12 | 19/19 |
| `backend/tests/CE.Tests/MultiUserCompaniesTests.cs` (nou) | trei utilizatori simultan, izolare, conflict, persistență | trece |
| `backend/tests/CE.Tests/MainDatabaseVerificationTests.cs`, `frontend/CE.Desktop.Tests/MainDatabaseUiTests.cs` (noi) | verificarea bazei principale, doar citire (`CE_MAIN_DB`) | trec pe baza principală |
| `docs/1C_2019_COMPANIES_IMPORT.md` (nou), `docs/DECISIONS.md` (D-094) | documentația importului (fără date confidențiale: depozitul este public) | — |

Raportul de verificare manuală și rapoartele pe firme: `research/companies/import_1c2019/` (local, ignorat de git).

## 2026-12-14 — Reluarea pe noul mediu; identificarea fără duplicate; comisioane vs salarii

**Analiză (fără modificări):** folderul = GitHub `a6cad0a`; compilare și teste pe Debian 13 / .NET 10.0.404; baza de dezvoltare `ce-postgres` (0001–0019, Alexcon) neatinsă; sursele `contabilitate 2012/` doar citite (inclusiv `1C 2019/Gristefauto SRL`). Documentația de continuitate: acest folder.

| Fișier | Motiv | Funcționalitate | Rezultat |
|---|---|---|---|
| `backend/src/CE.Platform/Matching/EntityMatching.cs` (nou) | cerința „fără companii și produse duplicate” | normalizarea denumirilor, `PartyMatcher`, `ItemMatcher` (D-091) | teste unitare + date reale |
| `backend/src/CE.Platform/Matching/BankOperationClassifier.cs` (nou) | comisioanele bancare confundate cu plățile către bancă / salariile | dicționar de sinonime, categoria `salary` (D-092) | 15 cazuri testate |
| `backend/src/CE.Infrastructure/PdfImport/PdfDocumentBuilder.cs` | partenerul doar după IDNO, articolul doar după denumirea exactă | folosește matcherele; IBAN-urile partenerului păstrate fără suprascriere; plata salarială → 531.1, angajatul doar după IDNP | testat pe Gristefauto |
| `backend/src/CE.Infrastructure/PdfImport/PdfParsers.cs` | — | `Categorize` folosește clasificatorul; motivul se păstrează | testat |
| `backend/src/CE.Platform/PdfImport/PdfImportModel.cs` | — | `BankTransaction.CategoryReason`, categoria `salary` | — |
| `backend/src/CE.Infrastructure/PdfImport/PdfImportVerifier.cs` | — | verificări: plăți salariale, clasificări de confirmat | — |
| `migrations/0023_entity_matching.sql` (nou), `migrations/README.md` | mai multe IBAN-uri per partener, codul articolului la furnizor | `ref.counterparty_iban`, `ref.item.article` — doar adăugări | aplicată în testele de integrare |
| `backend/src/CE.Platform/Catalogs/CatalogDescriptors.cs` | — | câmpul „Codul articolului la furnizor” în fișa articolului | — |
| `backend/src/CE.Application/DuplicateAuditContracts.cs`, `backend/src/CE.Infrastructure/Catalogs/DuplicateAuditService.cs` (noi) | auditul nomenclatoarelor | grupuri de duplicate, doar citire (D-093) | date reale: 2 grupuri cu același IDNO |
| `frontend/CE.Desktop/Views/DocumentViews.cs`, `MainWindow.cs`, `Services/AppServices.cs`, `Views/PdfImportView.cs` | — | Service → Duplicate în nomenclatoare; „salariu” în lista tranzacțiilor | compilează; neverificat vizual |
| `backend/src/CE.Infrastructure/CE.Infrastructure.csproj` | testarea constructorului de documente pe date reale | `InternalsVisibleTo CE.Tests` | — |
| `backend/tests/CE.Tests/EntityMatchingTests.cs` (nou) | — | 19 teste (unitare + Gristefauto real) | 19/19 trec |
| `frontend/CE.Desktop.Tests/LocalDatabaseTests.cs` | testul era rămas în urma codului din `a6cad0a` (refacerea bazei locale) | verifică `RecoverAsync`: parolă nouă, același port, datele păstrate | trece |
| `docs/DECISIONS.md` | D-091 … D-093 | — | — |
| `docs/project-continuity/*` (nou) | cerința de continuitate | 6 documente | — |

**Teste pe datele reale Gristefauto SRL** (baza 1C 7.7 `contabilitate 2012/1C 2019/Gristefauto SRL`, doar citită, importată într-o bază temporară):
- import: 2 920 documente, 5 693 înregistrări, 0 eșuate, reconciliere OK; 104 parteneri activi (97 cu IDNO de 13 cifre, 0 cu IBAN), 412 obiecte analitice;
- firma: „Gristefauto SRL” (IDNO 1019600055939) = „GRISTEFAUTO S.R.L.” după normalizare;
- partenerul real „Inspectoratul Fiscal de Stat” găsit și ca „INSPECTORATUL FISCAL DE STAT S.R.L.” (după IDNO și doar după denumire — al doilea caz marcat pentru confirmare); niciun partener nou creat;
- IBAN nou → devenit cont principal (partenerul nu avea IBAN); același IBAN cu IDNO-ul altui partener → conflict, asociere oprită;
- articolul real „piese auto” refolosit pentru „  PIESE AUTO ” (preț din nomenclator neschimbat); un articol nou apărut de două ori în aceeași factură creat o singură dată;
- extras: transfer salarial către bancă 25 000 → 531.1; „Comision pentru transfer salariu” 75 și „Com.Plati” 5,50 → 714.7; plata 1 200 către partenerul existent → 521.1 cu partenerul;
- duplicate reale: Caraus E D SRL / GBS S.R.L. (IDNO 1003600096513), Ministerul Finanțelor Trezoreria de Stat / Min. Fin. Trezoreria Teritorială Chișinău (IDNO 1006601000037) — nemodificate.

**Suita completă** (`dotnet test ContabilitateEnterprise.sln`, 14.12.2026, după modificări): backend **104/104**, interfață **14/14** — toate trec. Înainte de modificări: 85/85 și 13/14 (testul bazei locale, corectat).

**Neverificat aici:** importul PDF pe documente reale (PDF-urile nu sunt pe calculator), OCR (doar Windows), aspectul raportului nou (fără captură).

## Istoric verificabil (git)

| Data | Commit | Descriere (mesajul commit-ului) |
|---|---|---|
| 2026-12-01 | e60bd49 | Contabilitate Enterprise: etapele 0–10, inclusiv importul complet din 1C 7.7 |
| 2026-12-01 | 5712f4e | (mesaj informal) |
| 2026-12-01 | b7dec7e | (mesaj informal) |
| 2026-12-02 | a607506 | Declarații fiscale IU17 și ISAPTI17 (rezidenții parcurilor IT) |
| 2026-12-03 | 8cda7e7 | VEN12: anexele 1D, 1.1D, 2D, 2.1D și 7D rând cu rând |
| 2026-12-03 | df6661f | IPC21: toate codurile de venit, suma de control și Tabelul nr.1.1 |
| 2026-12-03 | 1b7b373 | VEN12: anexele 4D, 6D, 10D cu rânduri și anexa 8D |
| 2026-12-04 | 0f88a62 | Pachet Windows complet: PostgreSQL portabil inclus, baza locală creată și pornită automat |
| 2026-12-05 | a6cad0a | (GitHub, commit nou fără părinte, autor „contabil”) Import PDF, copiere F9, date fiscale firmă, balanța pe cont — D-083 … D-085 |

Detaliile fiecărei etape: `docs/PROGRESS.md`, `docs/DECISIONS.md` (D-001 … D-085), `docs/TEST_REPORT.md`, `docs/PDF_IMPORT_TEST_REPORT.md`.
