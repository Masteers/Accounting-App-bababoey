# PROJECT_STATUS — starea proiectului (actualizat 24.12.2026)

Proiectul de lucru: `~/Documents/Contabilitate 2026/Accounting-App-bababoey-main` — sistem contabil inspirat din **1C:Предприятие 7.7**
(configurația moldovenească), reconstruit pe .NET 10 + Avalonia + PostgreSQL. Direcția stabilită anterior se păstrează:
formulare, jurnale și funcționalități contabile reale, nu un proiect nou.

> Toate afirmațiile de mai jos sunt verificate în cod sau prin rularea testelor pe acest calculator, la data de mai sus.
> Ce nu s-a putut verifica este marcat explicit „neverificat”.

## 1. Ce este acest folder

| Fapt | Verificat cum |
|---|---|
| Conținutul este identic cu GitHub `main`, commit `a6cad0a` (05.12.2026, autor „contabil”) | `git archive origin/main` comparat fișier cu fișier (`diff -rq`): 0 diferențe |
| Folderul **nu** este un depozit git (nu are `.git`) | `ls -la` |
| Commit-ul `a6cad0a` de pe GitHub **nu are părinte**: istoria anterioară (8 commit-uri, 01.12 – 04.12.2026, până la `0f88a62`) a fost înlocuită pe GitHub; ea există doar local, în `~/Documents/Contabilitate 2026/Contabilitate_Enterprise/.git` | `git cat-file -p a6cad0a`, `git merge-base` → fără bază comună |
| Față de `0f88a62`, `a6cad0a` adaugă: importul PDF, „Импорт документов” pe categorii, copierea F9, IDNO validat la firme, balanța pe cont, configurarea firmei din JSON | `diff -rq` între cele două foldere; DECISIONS D-083 … D-085 |

## 2. Ce funcționează (verificat prin teste pe acest calculator)

Rezultatul testelor pe acest calculator (14.12.2026): **118 teste, toate trec** — 104 de integrare (PostgreSQL real prin Testcontainers) și 14 de interfață. Detalii: `CHANGELOG.md`.

- **Platforma**: mai multe firme, utilizatori, roluri (admin, contabil-șef, contabil, operator, vizualizare, manager, salarizare, auditor), drepturi, audit append-only, perioade contabile, numerotare.
- **Contabilitate**: plan de conturi RM (536 conturi din configurația 1C), operații manuale, înregistrări Dt/Ct echilibrate, rulaje lunare, balanța de verificare, fișa contului, balanța pe cont (pe subconto), închiderea perioadei.
- **Nomenclatoare**: parteneri (IDNO, cod TVA, IBAN), contracte, conturi bancare, angajați, mărfuri/servicii/materiale, gestiuni, cote TVA, unități.
- **Documente pe module cu jurnale separate**: achiziții (recepție), vânzări (factură cu TVA pe cote), bancă (extras, ordin de plată), casă, gestiune, mijloace fixe, salarii, operații contabile; copiere (F9), contabilizare / anulare.
- **TVA**: registrele livrărilor și procurărilor, calculul TVA.
- **Salarii**: parametri periodici, calculul salariului, plata, situația salariilor.
- **Declarații fiscale**: TVA12, VEN12 (cu anexele 1D–2.1D, 4D, 6D–8D, 10D), IPC21, IRM19, IALS21, IU17, ISAPTI17; calendar fiscal; stările până la „acceptată” doar cu referința SFS introdusă manual.
- **Import din 1C 7.7** (doar citire din sursă): planul de conturi, nomenclatoarele, documentele cu înregistrări, reconcilierea rulajelor. Verificat pe acest calculator pe baza reală **Gristefauto SRL** (2 920 documente, 5 693 înregistrări, 0 eșuate, reconciliere OK).
- **Импорт документов (PDF)**: categorii Банк / Поступления / Реализации, păstrarea PDF-ului original în baza de date, recunoaștere (e-Factura, extrase MAIB, ordine de plată), verificări în două niveluri, protecția la duplicate (hash, număr, tranzacții bancare deja înregistrate), documente create ca ciorne.
- **Nou (14.12.2026)**: identificarea centralizată a firmelor și articolelor fără duplicate, clasificarea comisioanelor bancare separat de salarii, raportul „Duplicate în nomenclatoare” — vezi `CHANGELOG.md`.
- **Server MCP** doar-citire, **pachet Windows** cu PostgreSQL inclus.

## 2a. Firmele din 1C 2019 (24.12.2026)

Baza principală conține cele 19 firme cerute (60 470 documente, 225 342 înregistrări), toate reconciliate cu 1C — vezi `docs/1C_2019_COMPANIES_IMPORT.md`.
Plus 2 firme-arhivă (istoricul vechi Divas 2017–2023 și DR Media Plus 2015–2019, D-095), închise, reconciliate cu 1C.
Rămân de verificat manual: codul fiscal Rec Solutions, codurile TVA lipsă, continuitatea soldurilor firmelor-arhivă, datele greșite din 1C (2027–2036),
58 de grupuri de duplicate în nomenclatoare (raportul local `research/companies/import_1c2019/VERIFICARE_MANUALA.md`).

## 3. Ce este incomplet

| Ce | De ce / starea |
|---|---|
| **PDF-urile reale Gristefauto** (e-Facturi, extrase MAIB, ordine de plată, „facturi scan”) | **Nu există pe acest calculator** (căutare pe tot discul: 0 rezultate). Testul `PdfImportTests` se oprește singur fără ele (variabila `CE_GRISTEFAUTO_DOCS`). Raportul anterior (`docs/PDF_IMPORT_TEST_REPORT.md`, 05.12.2026, Windows) nu a putut fi reprodus aici. |
| `research/companies/gristefauto_company.json` (configurarea firmei, D-083) | Lipsește (folderul `research/companies/` este ignorat de git, conține date confidențiale). Inventarul bazelor există doar în `../Contabilitate_Enterprise/research/companies/`. |
| **OCR pe Linux** | OCR-ul folosește `Windows.Media.Ocr` (doar Windows). Pe Linux PDF-urile scanate nu se recunosc (doar cele cu strat de text). Tesseract nu este instalat. |
| „Contabilitatea 2019” | Nu există un folder cu acest nume; bazele 1C din 2019 sunt în `contabilitate 2012/1C 2019/` (inclusiv `Gristefauto SRL`). Folderul sursă nu conține niciun PDF. |
| Unificarea duplicatelor | Raportul le arată (D-093); unificarea reversibilă cu audit nu este încă implementată. |
| Salarii din extras | Plata salarială se clasifică și primește contul 531.1; asocierea cu angajatul se face doar după IDNP (sigur); repartizarea pe angajați / perioade din listele de plată nu este implementată. |
| Retururi, corecții de facturi | Fără documente dedicate (Q-15 în `docs/QUESTIONS.md`, așteaptă răspuns). |
| Capturile 1C de referință | Nu au fost primite (Q-14). |
| Alexcon (programul) | Sursele programului Alexcon nu sunt pe calculator (D-084); există doar baza 1C „Alexcon Service”. |
| Anexele VEN12 3D, 5D, 9D; IPC21 pe subdiviziuni; SIMM24, UNIF25 | Neimplementate (motivele în `docs/TAX_DECLARATIONS.md`). |

## 4. Ce este defect (găsit la reluare)

| Problemă | Stare |
|---|---|
| `LocalDatabaseTests` aștepta ca a doua configurare a bazei locale să fie refuzată, dar codul din `a6cad0a` o reface (`RecoverAsync`) | **Corectat** testul (codul era intenționat), 14.12.2026 |
| Comisioanele bancare: orice plată către bancă era „comision” — un transfer salarial prin bancă (proiect salarial) ar fi fost înregistrat ca cheltuială cu comisioane | **Corectat** (D-092) |
| Partenerul se căuta doar după cod fiscal; articolul doar după denumirea exactă (`lower(name)`) — denumiri scrise diferit creau articole noi | **Corectat** (D-091) |
| `Directory.Build.props` trimite la D-090, care nu există în `docs/DECISIONS.md` (ultima decizie: D-085) | Documentat; deciziile noi încep de la D-091 ca să nu se suprapună cu eventuale decizii pierdute |
| Datele reale Gristefauto: 2 grupuri de parteneri cu același IDNO (Caraus E D SRL / GBS S.R.L.; două înregistrări ale Trezoreriei) | Raportate de auditul duplicatelor; nemodificate (decizia contabilului) |

## 5. Module existente

Vezi `ARCHITECTURE.md`. Pe scurt: `CE.Platform` (model, reguli pure), `CE.Application` (contracte), `CE.Infrastructure` (PostgreSQL, servicii),
`CE.Desktop` (Avalonia MDI în stilul 1C), teste de integrare (Testcontainers) și de interfață (headless).

## 6. Ce trebuie continuat

Vezi `TODO_NEXT.md` (priorități).
