# Importul firmelor din 1C 2019 (24.12.2026)

> Depozitul GitHub este **public**: acest document nu conține coduri fiscale, IBAN-uri, adrese, persoane sau sume.
> Raportul complet, cu înregistrările de verificat manual, este confidențial și rămâne local:
> `research/companies/import_1c2019/VERIFICARE_MANUALA.md` (plus câte un raport pe firmă și jurnalul importului) — folder ignorat de git.

## 1. Rezultat

Toate cele **19 firme cerute** sunt în baza principală a aplicației (PostgreSQL de dezvoltare `ce-postgres`, aceeași bază pentru toate firmele),
fiecare ca organizație proprie, cu planul de conturi, nomenclatoarele (parteneri, articole, angajați, conturi bancare) și documentele contabile
din arhivă. Pentru fiecare: **0 documente eșuate** și **reconcilierea rulajelor cu 1C: OK**.

| # | Firma cerută | Baza 1C folosită (sub `contabilitate 2012/`) | Perioada documentelor | Documente | Înregistrări | Parteneri | Articole | Angajați | Stare |
|---|---|---|---|---|---|---|---|---|---|
| 1 | Alexcon Service 2019 | `1C 2019/Alexcon Service 2019` | 2018 – 2026 | 1 892 | 2 881 | 48 | 5 | 2 | existentă, identică cu sursa; rechizite completate |
| 2 | B.metal | `1C 2019/B.metal` | 2020 – 2026 | 705 | 1 192 | 9 | 2 | 2 | importată |
| 3 | Gristefauto | `1C 2019/Gristefauto SRL` | 2019 – 2026 | 2 920 | 5 693 | 107 | 4 | 8 | importată |
| 4 | Magic Moments | `1C 2019/Magic Moments` | 2024 – 2026 | 736 | 1 199 | 41 | 11 | 2 | importată |
| 5 | Recmedia | `1C 2019/Recmedia Communications` | 2021 – 2026 | 963 | 1 799 | 53 | 7 | 2 | importată |
| 6 | Recsolutions | `1C 2019/recsolutions SRL` | 2026 | 10 | 11 | 4 | 2 | 2 | importată; codul fiscal de verificat |
| 7 | DrMedia | `1C 2019/DR Media Plus` | 2018 – 2026 | 1 798 | 4 970 | 119 | 61 | 2 | importată; istoricul 2015–2019 importat ca firmă-arhivă (§11) |
| 8 | Lumy Solutions | `1C 2019/Lumy Solutions` | 2021 – 2026 | 1 259 | 2 600 | 21 | 2 | 10 | importată |
| 9 | Radcom Distrib | `1C 2019/Radcom Distrib SRL` | 2025 – 2026 | 245 | 495 | 22 | 9 | 2 | importată |
| 10 | Hitservice | `1C 2019/Hit Service SRL` | 2019 – 2026 | 3 612 | 13 327 | 176 | 830 | 4 | importată (2 copii mai vechi ignorate) |
| 11 | Academia Piticilor | `1C 2019/Academia Piticilor 2019` | 2018 – 2026 | 3 725 | 9 023 | 250 | 39 | 21 | importată |
| 12 | GGM Architecture and Design | `1C 2019/GGM Architecture and Desigh` | 2024 – 2026 | 113 | 199 | 14 | 2 | 2 | importată |
| 13 | Captes | `1C 2019/Captes` | 2022 – 2026 | 147 | 317 | 24 | 3 | 3 | importată |
| 14 | Divas | `1C 2019/Divas` | 2022 – 2026 | 1 456 | 6 655 | 129 | 1 079 | 4 | importată; istoricul 2017–2023 importat ca firmă-arhivă (§11) |
| 15 | HexaProject | `1C 2019/Hexaproject SRL` | 2021 – 2026 | 506 | 1 017 | 12 | 2 | 2 | importată |
| 16 | Arion Sergiu | `1C 2019/Arion Sergiu II` | 2012 – 2026 | 1 578 | 3 564 | 123 | 120 | 6 | importată |
| 17 | Smart Laboratory | `1C 2019/Smart Laboratory Pro SRL` | 2020 – 2025 | 544 | 1 161 | 22 | 4 | 10 | importată |
| 18 | Amelion | `Yinsane Technologies SRL/Base _2013` | 2016 – 2023 | 382 | 869 | 13 | 0 | 4 | importată (baza e în afara `1C 2019`) |
| 19 | Tehmari IAR | `Tehmari Grup TVA` | 2014 – 2026 | 37 879 | 168 370 | 165 | 54 | 19 | importată (baza activă, cea mai completă) |
| | **Total** | | | **60 470** | **225 342** | **1 352** | **2 236** | **107** | |

Conturi bancare ale firmelor: 39, din care 17 cu IBAN (restul nu au IBAN în 1C).

## 2. Sursele

- Bazele 1C:Предприятие 7.7 (format DBF) din `contabilitate 2012/1C 2019/` și, pentru Amelion și Tehmari, din `contabilitate 2012/` — **doar citite**, niciun fișier modificat.
- Registrul 1C exportat `contabilitate 2012/baze_2026.reg` (titlurile bazelor folosite efectiv) — pentru identificarea Amelion și a bazei active Tehmari.
- Nu există PDF-uri în arhivă (căutare pe tot folderul: 0 fișiere PDF); documentele sunt înregistrările din 1C.

## 3. Identificarea firmelor și alegerea versiunii

Fiecare bază are constantele firmei (denumire, IDNO, cod TVA, adresă, formă juridică, CUATM, data înregistrării, contabil-șef …).
Identificarea s-a făcut după **IDNO** (constanta din 1C), apoi după denumirea normalizată și titlul din registrul 1C — nu după numele folderului.

Regula pentru aceeași firmă în mai multe baze (același IDNO):
1. baza **activă** (înregistrată în registrul 1C) și cu cele mai recente documente;
2. la egalitate, cea **mai completă**: se compară numărul de documente pe fiecare an (nu data fișierelor);
3. copiile care sunt instantanee mai vechi ale aceleiași baze (aceleași documente pe ani, mai puține în ultimul an) se ignoră;
4. bazele cu **perioade diferite** (o bază veche care se termină, una nouă care pornește cu solduri inițiale) **nu se unesc automat**:
   unirea ar dubla soldurile de deschidere; la decizia contabilului, istoricul vechi Divas și DR Media s-a importat ca firmă-arhivă separată (§11).

Situații găsite: Hit Service (3 baze → 1), Divas (2 baze cu date + 4 șabloane goale), DR Media (2 baze, perioade succesive),
Tehmari (4 baze), Alexcon (deja importată, identică cu sursa).

## 4. Ce s-a importat pentru fiecare firmă

- **Firma**: denumirea exactă din 1C, IDNO, cod TVA, forma juridică, adresa juridică și poștală, telefonul, localitatea, CUATM, CAEM, cod CNAS, data înregistrării;
  conducătorul, contabilul-șef și casierul ca setări ale firmei. Câmpurile lipsă din 1C au rămas goale — nimic inventat.
- **Planul de conturi** (planul RM din configurația 2022 sau planul din sursă la configurațiile vechi), **nomenclatoarele** cu codurile 1C.
- **Documentele** (achiziții, vânzări, bancă, casă, salarii, mijloace fixe, operații) cu înregistrările lor, numerele și seriile originale, autorul,
  legătura cu documentul 1C (`external_ref`). Ele sunt documente deja contabilizate în 1C: înregistrările reproduc exact 1C (reconcilierea o
  confirmă); importul **nu creează** mișcări noi. Documentele noi (ex. din importul PDF) rămân ciorne până la confirmare.
- Repartizarea pe jurnale (achiziții, vânzări, bancă, casă …) se face automat după tipul 1C și înregistrări.

## 5. Duplicate

| Ce | Găsite | Tratare |
|---|---|---|
| Firme (aceeași firmă în mai multe baze) | 5 firme cu 2–4 baze | o singură bază aleasă după regula de mai sus |
| Documente identice (tip, număr, dată, sumă) în aceeași firmă | 0 | — |
| Parteneri cu același IDNO în aceeași firmă | 30 de grupuri | raportate, **neunite** |
| Parteneri cu aceeași denumire / același IBAN | 5 / 1 grupuri | raportate |
| Articole / materiale cu aceeași denumire | 22 de grupuri | raportate |
| Același partener în mai multe firme (ex. firma de contabilitate ca furnizor) | 72 de coduri fiscale | **corect**: fiecare firmă are nomenclatorul ei; un furnizor nu devine organizație proprie |

Unirea partenerilor / articolelor duplicate schimbă analitica înregistrărilor față de 1C, deci se face doar după decizia contabilului
(Service → Duplicate în nomenclatoare arată grupurile; unificarea reversibilă este pasul următor).

## 6. Verificări

1. **Integritatea datelor** — pentru fiecare firmă: numărul documentelor și înregistrărilor din bază = cel raportat de import; IDNO prezent;
   firmele, partenerii, articolele, conturile bancare numărate (tabelul de mai sus).
2. **Integritatea contabilă** — reconcilierea rulajelor Dt/Ct pe fiecare cont cu 1C: OK la toate cele 19; balanța de verificare pe toată perioada:
   rulaj Dt = rulaj Ct la fiecare firmă; nicio înregistrare și niciun subconto care să trimită la altă firmă.
3. **Funcționalitatea aplicației** — în fereastra principală (test headless pe baza principală, doar citire): lista firmelor arată cele 19;
   pentru fiecare firmă jurnalul general se deschide și conține doar documentele ei; jurnalele pe an se încarcă în cel mult 7,1 s (Tehmari);
   balanța, nomenclatoarele și auditul duplicatelor funcționează; o declarație VEN12 se generează pentru fiecare firmă (bază temporară).
   Documentele PDF: arhiva nu conține PDF-uri, deci nu există PDF-uri de deschis pentru aceste documente.

## 7. Mai mulți utilizatori și „cloud”

- Toate firmele sunt în **aceeași bază centrală**; accesul fiecărui utilizator se dă pe firme (Service → Utilizatori).
- Testul `MultiUserCompaniesTests`: trei utilizatori lucrează simultan pe două firme importate — salvări paralele cu numere diferite,
  izolarea firmelor (un utilizator fără acces nu vede firma; vizualizatorul nu poate salva; documentul unei firme nu se citește prin alta),
  conflictul de modificare (a doua salvare pe o versiune veche este refuzată) și citirea datelor după închiderea tuturor conexiunilor.
- **Render**: în depozit nu există nicio configurare de deployment (nici `render.yaml`, nici `Dockerfile`); ramura locală `cloud-render`
  este identică cu `main`. Aplicația este desktop și se conectează direct la PostgreSQL. Deployment-ul pe Render **nu a putut fi verificat**:
  nu există. Pentru lucrul de pe mai multe calculatoare, baza centrală trebuie să fie un PostgreSQL accesibil din rețea (Fișier → Conexiune).

## 8. Modificări în cod și în baza de date

| Ce | Detalii |
|---|---|
| `OneC77Importer` | rechizitele complete ale firmei din constantele 1C (D-094); IBAN-ul din denumirea elementului „Банки”; elementele marcate pentru ștergere în 1C se marchează după importul documentelor (înainte, 38 de documente Academia Piticilor erau refuzate) |
| Baza principală | backup înainte de import (`../backups/contabilitate_inainte_import_1c2019_*.dump`, în afara depozitului); migrările 0020–0023 aplicate (doar adăugări); 18 firme importate; Alexcon: câmpurile goale completate din 1C și 15 IBAN-uri ale conturilor firmelor completate din denumirea 1C — cu audit |
| Teste noi | `Companies1C2019Tests` (19 importuri în baze temporare), `MultiUserCompaniesTests`, `MainDatabaseVerificationTests` și `MainDatabaseUiTests` (doar citire, rulează numai cu `CE_MAIN_DB`) |

Rollback: `pg_restore --clean -d contabilitate <backup>` readuce baza la starea dinaintea importului.

## 9. Teste

Vezi `docs/TEST_REPORT.md` și `docs/project-continuity/CHANGELOG.md` (rezultatele rulării din 24.12.2026).

## 10. Publicare

- Commit `0d9523e` „Import and integrate all companies from 1C 2019” pe `main`, push reușit la 24.12.2026 (`d555231..0d9523e`), fără force push.
- Înainte de push: ramura și fișierele verificate; testele (125 + 15) trec; migrații: niciuna nouă în acest commit (0023 era deja publicată);
  căutare de parole, chei, coduri fiscale și IBAN-uri în modificări — niciuna (un IBAN real dintr-un comentariu a fost înlocuit cu un exemplu fictiv);
  `config/appsettings.Development.json` (parola bazei) și `research/companies/` (rapoartele cu date reale) sunt ignorate de git.
- Bazele 1C, baza PostgreSQL și backup-ul nu sunt în depozit.

## 11. Firme-arhivă: istoricul vechi Divas și DR Media (24.12.2026, D-095)

La decizia contabilului, bazele vechi ale acelorași firme s-au importat ca **firme-arhivă separate**, legate de firma activă
(`core.company.archive_of`), nu unite cu ea (unirea ar dubla soldurile de deschidere ale bazei noi):

| Firma-arhivă | Baza 1C (doar citită) | Perioada | Documente | Înregistrări | Închisă până la |
|---|---|---|---:|---:|---|
| Divas SRL — arhivă 1C 2017–2023 | `contabilitate 2012/Divas-VMT SRL` | 31.12.2017 – 30.06.2023 | 2 017 | 9 287 | 06.2023 |
| DR Media Plus SRL — arhivă 1C 2015–2019 | `1C 2019/1Cv7drmediaplus050919` | 05.10.2015 – 04.09.2019 | 1 026 | 2 596 | 09.2019 |

- **Identificarea**: baza Divas-VMT are în constante același cod fiscal și același cod TVA ca Divas SRL. Baza veche DR Media nu are
  constantele firmei (nici denumire, nici cod fiscal); s-a atașat la DR Media Plus pe baza dovezilor: IBAN-ul firmei și codul ei fiscal apar în
  nomenclatoarele bazei vechi, 11 parteneri comuni, numele folderului și continuitatea soldurilor (mai jos). Importul refuză o bază al cărei cod
  fiscal din constante diferă de al firmei active (testat cu o bază a altei firme).
- **Reconcilierea**: 0 documente eșuate, rulajele identice cu 1C la ambele. Înregistrările cu sumă zero nu se importă (ca la celelalte firme).
- **Continuitatea** (informativ, pe conturi sintetice): soldurile arhivei în ziua soldurilor inițiale ale bazei noi coincid la DR Media pentru
  12 din 18 conturi (31.12.2018) și la Divas pentru 20 din 25 (31.05.2023). Diferențele (mijloace fixe și amortizarea lor la Divas, conturi
  extrabilanțiere la DR Media etc.) sunt în raportul local de verificare manuală.
- **Protecție**: perioadele firmei-arhivă sunt închise până la luna ultimului document, deci documentele importate nu se pot modifica.
  Redeschiderea rămâne posibilă doar cu dreptul de redeschidere a perioadelor și se înregistrează în jurnalul de audit.
- **Codul fiscal** rămâne unic între firmele active; o firmă-arhivă poate avea codul fiscal al firmei active (migrarea 0024, doar adăugări:
  coloana `archive_of` și indexul unic refăcut cu condiția `archive_of is null`).
- **Comanda**: `ContabilitateEnterprise --import-1c "<folder>" --as <login> --archive-of <codul fiscal al firmei active>`.
- **Backup** înainte: `../backups/contabilitate_inainte_arhive_divas_drmedia_*.dump` (în afara depozitului). **Rollback**: `pg_restore --clean`
  din acest backup.
- Baza principală are acum 21 de firme (19 active + 2 arhive): 63 513 documente. Verificările pe baza principală
  (`MainDatabaseVerificationTests`, `MainDatabaseUiTests`) trec cu toate cele 21.
