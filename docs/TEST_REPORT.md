# TEST_REPORT — raportul testelor (2026-12-01)

Rulare: `dotnet test ContabilitateEnterprise.sln` — PostgreSQL 17 real, pornit automat prin Testcontainers, câte o bază nouă pentru fiecare test. **Date de test separate**: firme, parteneri, articole „(test)”; bazele 1C sunt doar citite (testele de import), niciodată modificate.

| Proiect | Teste | Rezultat | Durata |
|---|---:|---|---|
| `backend/tests/CE.Tests` (integrare) | 62 | **toate trec** | ~7 min (include importul celei mai mari baze 1C: 168 370 înregistrări) |
| `frontend/CE.Desktop.Tests` (interfață, headless + capturi) | 11 | **toate trec** | ~1 min |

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

`docs/screenshots/`: clasificarea **40_clasificarea_documentelor.png**, fereastra principală și nomenclatorul **34_nomenclator_gestiuni.png**, jurnalele **35_jurnal_achizitii.png**, **37_jurnal_banca.png**, **38_jurnal_casa.png**, factura **19_factura.png**, forma de tipar **33_receptie_forma_de_tipar.png**, ferestrele multiple **39_ferestre_multiple.png**, meniul **36_meniu_jurnale.png**.
