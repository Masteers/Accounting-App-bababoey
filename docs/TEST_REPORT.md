# TEST_REPORT — raportul testelor (2026-12-03)

Rulare: `dotnet test ContabilitateEnterprise.sln` — PostgreSQL 17 real, pornit automat prin Testcontainers, câte o bază nouă pentru fiecare test. **Date de test separate**: firme, parteneri, articole „(test)”; bazele 1C sunt doar citite (testele de import), niciodată modificate.

| Proiect | Teste | Rezultat | Durata |
|---|---:|---|---|
| `backend/tests/CE.Tests` (integrare) | 127 | **toate trec** (24.12.2026, Linux) | ~6–9 min (include importul celei mai mari baze 1C: 168 370 înregistrări) |
| `frontend/CE.Desktop.Tests` (interfață, headless + capturi) | 15 | **toate trec** (24.12.2026, Linux) | ~1,5 min |

## Scenariul contabil complet (`ScenarioTests`, nou)

| # | Scenariu | Verificare | Rezultat |
|---|---|---|---|
| 1–3 | Factură de achiziție 10 × 100 + TVA 20%, contabilizată | stoc 10 buc / 1 000; furnizor 1 200 (credit); TVA de dedus 200 | ✔ |
| 4–5 | Factură de vânzare 4 × 150 + TVA | stoc 6 / 600 (ieșire la cost mediu 100); client 720; TVA 534.4 = 80 | ✔ |
| 6–7 | Extras bancar: încasare 720 de la client, plată 500 furnizorului | banca 220; **casa neatinsă (0)** | ✔ |
| 8–9 | Dispoziție de încasare 100 (client), de plată 60 (furnizor) | casa 40; **banca neatinsă (220)** | ✔ |
| 10 | Soldurile de decontări | client −100 (avans), furnizor −640 | ✔ |
| 11 | Jurnalele | 5 documente, fiecare o singură dată; banca: încasare 720 / plată 500, „Încasări și plăți”; casa: partenerul din nomenclator; vânzarea: client, depozit, MDL, **total 720**; autorul completat | ✔ |
| 12 | Anularea contabilizării vânzării | 0 înregistrări; stocul revine la 10 / 1 000; clientul −820 | ✔ |
| 13 | Recontabilizare (de două ori) | același număr de înregistrări, stoc 6 / 600 — **efectele nu se dublează**; rulajele lunare = înregistrările | ✔ |
| 15 | Balanța | total debit = total credit | ✔ |
| err | Stoc insuficient (vânzare 50 buc.) | refuzată, stocul neschimbat | ✔ |
| err | Document incomplet (fără furnizor) | refuzat | ✔ |
| err | Referință inexistentă (articol inexistent) | refuzat | ✔ |
| err | Perioadă închisă | nu se poate salva un document nou nici anula unul existent | ✔ |

Scenariul 14 (generarea și tipărirea facturilor) este acoperit de testele de interfață.

## Declarații fiscale, firme, MCP (noi)

| Test | Ce verifică | Rezultat |
|---|---|---|
| `TaxTests.Official_formulas_are_evaluated_exactly` | formulele oficiale TVA12 (12, 13, 20, 21, 23) și VEN12 (010, 040, 090, 120, 190, 100) | ✔ |
| `TaxTests.Tva12_ven12_ipc21_generate_validate_and_keep_versions` | TVA12 din facturi la 20%, 8% și scutite: boxele 1, 2, 6, 14, 15, 12, 13, 20, 21, 23; anexa TVA FACT (c/f, serie, număr, dată, sume); eroarea blocantă pentru cumpărătorul fără cod fiscal; versiune nouă după corectarea partenerului; boxa 24 peste excedent → blocant; boxa calculată nu se modifică manual; validare → pregătită → transmisă doar cu referință → nu se mai modifică / regenerează; corectarea înlocuiește versiunea transmisă; boxa 19 din boxa 23 a lunii precedente; VEN12 (0101, 010, 110 lipsă → blocant, 120; anexele 4D/6D/10D salvate → 0902, 140, 130, 150, 0902 > 0901 blocant, 10D ≠ 170, coloane nenumerice refuzate, 0902 nu se mai modifică manual, rândurile preluate în versiunea nouă); IPC21 din salariul contabilizat (SAL, Tabelul 2, avertisment CPAS); UNIF25 refuzat; calendarul (termenul 25.06.2026, ISAPTI17 doar pentru parc IT) | ✔ |
| `TaxTests.Irm19_deadline_and_classifier_checks_follow_the_instruction` | IRM19: termenul de 10 zile lucrătoare (01.05.2026 → 15.05.2026); verificările din instrucțiune: coduri din afara anexelor 7, 8, 9, col.9 lipsă la încetare, col.6/7 incomplete, col.5 la angajare, IDNP lipsă | ✔ |
| `TaxTests.Irm19_from_employee_cards_and_manual_entries` | IRM19 pe 02–06.03.2026 din fișe: angajarea (05), eliberarea (02 + motivul 114, CPAS), militarul (08, motiv lipsă → blocant); contact lipsă → blocant; înscrierea manuală (categoria 157) păstrată la recalculare; coloană necunoscută refuzată; validare fără erori; înscriere duplicată în altă informație → avertisment; calendarul pe zile cu termen 16.03.2026 | ✔ |
| `TaxTests.Ials21_exemption_split_and_country_classifier` | IALS21: defalcarea scutirii (personală + soț + 2 întreținuți = 5 940,00 → P 2 475, Sm 1 815, N 1 650), scutirea majoră, fișa schimbată → avertisment; 250 de coduri de țară; termenul 25.01 | ✔ |
| `TaxTests.Ials21_from_posted_payroll_of_the_year` | IALS21 din salariile contabilizate pe ianuarie–februarie 2026: 2 înscrieri SAL, brut 36 000, țara ROU, TOTAL și suma de control; erori blocante pentru codul soțului și codurile persoanelor întreținute lipsă; după completarea fișei — versiunea 2 fără erori, anexa persoanelor întreținute; ordinea coloanelor anexelor | ✔ |
| `TaxTests.Iu17_formulas_take_the_maximum_of_the_two_bases` | IU17: 010 = 011 + 012, 7% → 6 860; 2 × 15 000 × 30% = 9 000; 030 = max; ponderea anexei 50%; cumulul anual; `max(a,b)` în evaluator | ✔ |
| `TaxTests.Iu17_from_sales_account_and_employee_cards` | IU17 pe februarie / martie 2026: 611 al lunii cu documentele-sursă, salariații din fișe (eliberat pe 3 martie — numărat; eliberat în februarie / angajat în aprilie — nu), codul rezidentului și salariul mediu lipsă → blocante; salariul mediu preluat din februarie; cumulul anexei cu ajustarea din februarie; rândul 2 > rândul 1 → blocant; termenul 25.04 | ✔ |
| `TaxTests.Ipc21_other_income_sources_totals_control_sum_and_dividends_table` | IPC21: codul 61 col.4 = 43 000 (inclusiv codul 32 fără col.5), col.5 = 3 320, suma de control = 3 320 − 360 − 600; Tabelul 1.1: prorata 0,33, col.7 = 9 900; generarea: col.5 > col.4 blocant, dividende fără Tabelul 1.1 avertisment, col.6 preluată din VEN12 2025 (rândul 170 = 120), valorile manuale păstrate în versiunea nouă | ✔ |
| `TaxTests.Ven12_annexes_follow_the_official_rows_and_formulas` | VEN12: 1D (dividende −3 000, mijloace fixe +500, donația 4 000 din 1.1D) → 020 = 1 500; 2.1D: limita 0,75% × 1 001 500 = 7 511,25, reprezentanța 10 000 → 0304 = −2 488,75; amenzi −1 000 → 030 = −3 488,75; 040; 7D: 16014 = 40 000, 1601 = min(16018; 16019); rândurile omise 0202/0203/0208; `min(a,b)` | ✔ |
| `TaxTests.Ven12_row_annexes_follow_the_official_examples` | VEN12 4D: exemplul oficial 10 000 → 1 200 (12%), rândul gol eliminat; 6D: 12 000 × 25% = 3 000; 0901 = 60 000, 0902 = 10 000, 090 = 50 000, 140 informativ (150 = 6 000 − 3 000); coloane străine / sume negative refuzate; 10D numerotat, codul localității lipsă și totalul ≠ 170 blocante; 0902 > 0901 și procent 0 în 6D blocante; 8D 2 × 4 boxe | ✔ |
| `TaxTests.Isapti17_from_posted_payroll_of_the_year` | ISAPTI17 din salariile contabilizate pe ianuarie–martie 2026: 2 înscrieri, brut 30 000 / 3 luni și 16 000 / 2 luni (angajat din februarie), total și suma de control 46 000, documentele-sursă; codul rezidentului și IDNP lipsă → blocante; după completare versiunea 2 fără erori; col.5 = 13 → blocant; termenul propus 25.03.2027; ordinea coloanelor | ✔ |
| `TaxTests.Company_duplicate_copies_configuration_not_identity_or_data` | duplicarea firmei: fără cod fiscal, cu CUATM/CAEM/regim/localitate și responsabili, fără documente; dezactivarea; CUATM invalid refuzat | ✔ |
| `McpTests.Read_only_tools_list_documents_and_diagnose` | protocolul MCP (initialize, notificări, tools/list cu `readOnlyHint`, tools/call), cele 6 instrumente, diagnosticul documentului, erorile (parametri, document inexistent, instrument/metodă necunoscută, JSON invalid), bucla stdio | ✔ |
| `ShellTests.Tax_declarations_calendar_and_invoice_vat_by_rate` | factura cu 20% și 8%: „Bază TVA 20% / TVA 20%”, „Bază TVA 8% / TVA 8%”, c/f organizație și partener, „Creează nou”; fereastra TVA12 (25 de boxe, tipul manual/calculat, antetul cu c/f), export CSV; calendarul fiscal (12 perioade TVA12, mai „Generată”); IRM19, IALS21, IU17, ISAPTI17, VEN12 cu filele anexelor în ordinea formularului și anexa 4D cu rânduri (capturile 44–49) | ✔ |
| `LocalDatabaseTests.Bundled_server_is_created_migrated_stopped_and_restarted` | baza locală inclusă (D-082) cu binarele PostgreSQL 17 ale sistemului: initdb, port ≥ 55432, doar localhost, parolă de 36 de caractere, fișierul parolei șters, migrările, a doua configurare peste aceleași date reface accesul (parolă nouă, același port, pg_hba restaurat, parola veche refuzată), oprire → conexiunea eșuează, repornire → schemele core/doc/tax există, parola greșită refuzată | ✔ |
| `EntityMatchingTests` (19) | normalizarea denumirilor (S.R.L., diacritice, forme juridice); identificarea firmelor (IDNO, TVA, IBAN, denumire, conflicte, același nume cu alt IDNO, duplicate IDNO); articole (cod furnizor, denumire, asemănătoare doar propuse); 15 operațiuni bancare (comisioane, salarii, buget, parteneri); **Gristefauto SRL real**: import 1C, audit duplicate, partener/IBAN/articol refolosite, extras salariu vs comisioane | ✔ |
| `Companies1C2019Tests` (19) | fiecare dintre cele 19 firme cerute: importul bazei alese într-o bază nouă, 0 documente eșuate, reconcilierea rulajelor cu 1C, numărul documentelor și înregistrărilor, IDNO, auditul duplicatelor, VEN12 generat din înregistrările importate | ✔ |
| `ArchiveCompaniesTests` (2) | istoricul vechi Divas și DR Media importat ca firmă-arhivă: legat de firma activă, 0 documente eșuate, reconciliere OK, perioade închise (documentele nu se pot modifica), fără legături cu analitica altei firme; refuzul importului fără opțiunea de arhivă și al unei baze cu alt cod fiscal; continuitatea soldurilor afișată (D-095) | ✔ |
| `MultiUserCompaniesTests` | trei utilizatori simultan pe două firme reale: salvări paralele cu numere distincte, izolarea firmelor, vizualizatorul nu salvează, conflict de versiune refuzat, datele citite după închiderea conexiunilor | ✔ |
| `MainDatabaseVerificationTests`, `MainDatabaseUiTests` | doar cu `CE_MAIN_DB` (altfel se opresc singure): pe baza principală, pentru fiecare firmă — jurnalul general = documentele din bază, balanța Dt = Ct, nicio legătură între firme; în fereastra principală lista celor 19 firme și jurnalul fiecărei firme. Rulate la 24.12.2026: trec | ✔ |

## Repartizarea pe jurnale (D-067) — pe datele reale importate

| Bază (doar citită) | Documente | Repartizare | Neclasificate | Fără dubluri |
|---|---:|---|---:|---|
| Alexcon Service 2019+ (configurația 2022) | 1 892 | vânzări 855, bancă 806, operații 190, mijloace fixe 26, achiziții 13, gestiune 2 — **verificate exact în test** | 0 | ✔ |
| Alexcon „Base _2013” (configurație veche) | 476 | bancă 198, vânzări 97, operații 97, casă 78, achiziții 4, gestiune 2 | 0 | ✔ |
| Tehmari Grup (cea mai mare bază) | 37 879 | toate jurnalele | 3 121, cu motiv (casă fără 241; facturi primite fără 521/522) | ✔ |

Controlul „jurnal general = suma jurnalelor specializate + neclasificate” este afișat și în raportul din program (Service → Clasificarea documentelor pe jurnale).

## Interfața (`ShellTests`)

| Test | Ce verifică |
|---|---|
| Primul administrator, autentificare | crearea administratorului, login |
| Operație manuală + rapoarte | formular, salvare, contabilizare, balanța, fișa contului, planul de conturi, jurnalul general |
| Banca și casa | extras, dispoziții, tipărirea dispoziției (HTML), registrul de casă, actul de verificare |
| Stocuri | factura de achiziție (forma de tipar cu furnizor, nr. factură furnizor, 1 200,00; **PDF valid**), factura de vânzare (contabilizare, tipărire, suma în litere), situația stocurilor, inventarierea |
| TVA, mijloace fixe, salarii, închidere | formulare, calcule, rapoarte, tipărire |
| **Interfața 1C** (extins) | meniul în ordinea 1C (Fișier … Ajutor); nomenclatorul gestiunilor cu coloanele lui și **Solduri** (12 buc. / 300,00); tipărirea listei; **jurnalul achizițiilor** cu coloanele Nr. document, Data, Furnizor, Depozit, Valută, Total, Stare; **export CSV**; jurnalul vânzărilor gol; **copierea** unui document (nou, contabilizat ca 000002 în data de lucru); **jurnalul bancar** (Cont bancar, Partener, Tip operațiune, Încasare 900 / Plată 360, Valută); **jurnalul de casă** (casieria 241.1, încasare 200); **șase ferestre deschise simultan** cu butoanele lor în bara de jos; coloanele №/Data/Serie/Număr, ascunderea automată a coloanei goale „Serie” în export; **raportul de clasificare** (4 documente = 4 repartizate, fiecare o singură dată) |

## Probleme găsite de teste și corectate

| Problemă | Corecție |
|---|---|
| Factura de vânzare contabilizată apărea cu suma + costul descărcat (720 + 400 = **1 120**) | suma documentului nu mai e suprascrisă la contabilizare (D-065); migrarea 0015 corectează facturile existente din perioadele deschise |
| În jurnalul de casă, coloana partener arăta persoana („Persoană test”) în locul partenerului din nomenclator | interogarea preferă partenerul (subconto) și apoi persoana |
| Câmpurile din stânga antetului facturii acopereau etichetele din dreapta la ferestre înguste | câmpurile se încadrează în coloana lor |
| Sortarea după dată și sume în jurnale era alfabetică (texte formatate) | sortare după valoarea reală (dată / număr) |

## Capturi pentru comparația cu 1C 7.7

`docs/screenshots/`: factura cu TVA pe cote **41_factura_tva_pe_cote.png**, declarația **42_declaratia_tva12.png**, calendarul **43_calendar_fiscal.png**, clasificarea **40_clasificarea_documentelor.png**, fereastra principală și nomenclatorul **34_nomenclator_gestiuni.png**, jurnalele **35_jurnal_achizitii.png**, **37_jurnal_banca.png**, **38_jurnal_casa.png**, factura **19_factura.png**, forma de tipar **33_receptie_forma_de_tipar.png**, ferestrele multiple **39_ferestre_multiple.png**, meniul **36_meniu_jurnale.png**.
