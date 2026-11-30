# PROGRESS

## 2026-12-01 — Etapa 10: Import complet din 1C 7.7 ✅

Realizat:
- **Generațiile vechi de configurație** (MD criptat): structura și numele atributelor se citesc din `1Cv7.DD` (D-053); planul de conturi se preia din `1SACCS` (D-054); nomenclatoarele de subconto se deduc din date, cu avertismente „de verificat” (D-055); migrarea `0013` (tipul „Alte obiecte analitice”).
- **Solduri inițiale la o dată** (D-057): în Service → Import („Doar soldurile inițiale la data…”) și în linia de comandă (`--opening aaaa-ll-zz`).
- **Baze mari** (D-056): scriere în loturi cu `COPY`, reconstruirea rulajelor la final. Alexcon 2019: 1 892 documente în ~9 s (înainte 48 s).
- **Verificat pe date reale (citite doar):**
  - Alexcon Service, baza veche 2013: 476 documente, 769 înregistrări, 0 eșuate, rulajele identice cu 1C;
  - Tehmari Grup (cea mai mare bază): 37 879 documente, 168 370 înregistrări, 0 eșuate, rulaje identice, ~99 s; cu solduri la 01.01.2021: 16 279 documente, soldurile finale identice cu 1C, bilanț 2021 echilibrat (607 787,80).
- Teste: 61 de integrare + 10 UI (toate trec); executabilele win-x64 și linux-x64 republicate.
- **Celelalte firme** se importă la fel, una câte una (interfața sau `--import-1c`); importul este refuzat dacă firma (codul fiscal) există deja.

Limitări: la bazele vechi planul de conturi rămâne cel din sursă (denumiri în rusă), deci modulele care presupun conturile RM curente (TVA 534.4, salarii 531.1 …) pot cere ajustări; deducția nomenclatoarelor trebuie verificată de contabil (avertismente); documentele fără înregistrări contabile nu se importă.

**Următorul pas propus:** importul celorlalte firme în baza de lucru (la confirmarea utilizatorului) sau finisare (copii de siguranță, drepturi, conversia planurilor vechi la planul RM).

## 2026-11-30 — Etapa 9: Închiderea perioadei și situațiile financiare ✅

Realizat:
- Migrarea `0012_closing.sql`: antetul documentelor de închidere; structura rapoartelor financiare (`acc.report_line`).
- **Închiderea conturilor de venituri și cheltuieli** (Dt 351 Ct 7xx, Dt 6xx Ct 351, pe analitică; opțional rezultatul net Dt 351 Ct 333.1 / Dt 333.2 Ct 351), cu **previzualizarea** înregistrărilor; **Transferul rezultatului** (333 → 332); **Reevaluarea valutară** la cursul oficial (622.1 / 722.1).
- **Bilanțul** (la începutul și sfârșitul perioadei, cu controlul total active = total capital propriu și datorii) și **Situația de profit și pierdere** (perioada curentă și aceeași perioadă a anului precedent), pe structură configurabilă (D-050) cu editor de linii și formule.
- **Cartea mare** (lunar, pe cont) și **Șahmatka** (rulaje între conturile sintetice; tipărită ca matrice Dt × Ct).
- **Verificat pe datele reale Alexcon:** profitul net 2019 calculat = **650 314,91 lei**, exact suma trecută în 1C (Dt 351 Ct 333.1); bilanțul la 31.12.2025 echilibrat (45 338,93 = 45 338,93).
- Meniul **Închidere**.
- Teste: 59 de integrare + 10 UI (toate trec).

Limitări: formularele oficiale MF ale situațiilor financiare (rânduri/coduri) trebuie configurate în structură; închiderea conturilor de gestiune (clasa 8) nu este automatizată; Jurnal-order nu este implementat.

**Următorul pas propus:** Etapa 10 — completarea importului din 1C 7.7 (generațiile vechi de configurație, solduri inițiale la o dată) și importul celorlalte firme; sau finisare (copii de siguranță, drepturi, performanță pe bazele mari).

## 2026-11-30 — Etapa 8: Salarii (calcul și plată) ✅

Realizat:
- Migrarea `0011_payroll.sql`: parametrii de salarizare periodici (`core.payroll_param`, cu sursa), scutirile angajatului (personală, majorată, soț/soție, persoane întreținute, contul de cheltuieli), documentele de calcul și plată.
- **Parametrii de salarizare** (Salarii → Parametrii de salarizare): valori cu „valabil de la” și sursă; valorile implicite sunt marcate „DE VERIFICAT” (D-044, D-045). Surse consultate pentru valorile implicite (necesară verificarea pe textul oficial): angajatori.md, finexpert.md, salarii.md, stiri.md, monitorul.fisc.md.
- **Calculul salariului**: „Completează” aduce toți angajații activi cu salariul din fișă și zilele lucrătoare ale lunii; recalcul la fiecare modificare; formula D-046 verificată pe exemplul public 10 000 → 8 305 lei; refuzul dublei calculări a aceleiași luni.
- **Plata salariului**: „Completează datoriile” = soldul 531.1 pe angajat; plata de pe card (244.2), casă sau bancă.
- **Tipărire**: statul de plată (cu semnături) și fluturașii fiecărui angajat; **Situația salariilor** pe lună (calculat, reținut, plătit, datorat).
- Contabilizarea după înregistrările reale din bazele 1C (Academia Piticilor, Hit Service, Ok Desert) (D-047).
- Teste: 57 de integrare + 9 UI (toate trec).

Neincluse (D-048): concedii, indemnizații medicale, pontaj, declarațiile IPC18 / REV5.

**Următorul pas propus:** Etapa 9 — închiderea perioadei și situațiile financiare (închiderea conturilor de venituri/cheltuieli, bilanțul, situația de profit și pierdere).

## 2026-11-30 — Etapa 7: Mijloace fixe ✅

Realizat:
- Migrarea `0010_fixed_assets.sql`: fișa mijlocului fix (nr. inventar, subdiviziune, data punerii în funcțiune, metoda, rata anuală / durata, valoarea reziduală, începutul amortizării, conturile de amortizare și cheltuieli, data ieșirii, „nu se amortizează”) și rândurile documentelor.
- Documente: **Punerea în funcțiune** (Dt 123.x / Ct 121.x, 521.x…, cu partener), **Calculul amortizării** (butonul „Calculează” completează luna pentru toate mijloacele fixe în exploatare; Dt 713.2 / Ct 124.x), **Ieșirea** (Dt 124.x Ct 123.x amortizarea cumulată + Dt 721.2 Ct 123.x valoarea rămasă).
- Reguli (D-040…D-042), luate din înregistrările 1C ale firmei Alexcon Service: amortizarea lunară reprodusă exact (429,17 lei); dubla amortizare a aceleiași luni e refuzată.
- **Registrul mijloacelor fixe** la o dată: valoarea de intrare, amortizarea cumulată, valoarea contabilă, amortizarea lunii, starea.
- Câmpuri de tip „cont” în nomenclatoare (generic, reutilizabil); importatorul 1C preia acum și fișele mijloacelor fixe (rată, dată, conturi).
- Constatare pe datele reale: în 1C, la Alexcon Service lipsește amortizarea pentru noiembrie 2025 (26 de luni înregistrate din cele 27 dintre octombrie 2023 și decembrie 2025); programul o propune la calcul.
- Fișa mijlocului fix al Alexcon (importată înainte de această etapă) a fost completată în baza de dezvoltare cu valorile din 1C.
- Defecte găsite de teste și corectate: câmpurile obligatorii cu valoare implicită erau refuzate; ultimul rest de 0,01 lei la metoda pe durată; starea „ieșit”.
- Teste: 54 de integrare + 8 UI (toate trec).

Limitări: OMVSD (D-043), reevaluarea și deprecierea, metoda degresivă, imobilizările necorporale (112/113 — aceeași logică, încă nelegată).

**Următorul pas propus:** Etapa 8 — Salarii și personal.

## 2026-11-30 — Etapa 6: TVA ✅ (fără transmiterea la SFS)

Realizat:
- Migrarea `0009_vat.sql`: seria și numărul facturii fiscale pe facturi; rânduri **scutite de TVA** (distincte de cota 0%).
- **Registrul livrărilor** și **Registrul procurărilor**: pe documente contabilizate, cu factura (seria/nr., data), partenerul, codul fiscal și codul TVA, bazele și TVA pe cote 20% / 8% / alte / 0% / scutite; total; tipărire; deschiderea documentului din registru.
- **Calculul TVA pe perioadă**: TVA calculată, TVA spre deducere (doar pentru plătitori), TVA de plată sau spre deducere/restituire; **control** față de rulajele contului 534.4 și semnalarea diferențelor din alte documente (operații manuale, import 1C); avertismente: facturi cu TVA fără serie fiscală, furnizori fără cod TVA.
- Formularele: câmpul „Factura fiscală (seria, nr.)” pe factură, bifa „Scutit de TVA” pe rânduri; meniul **TVA**.
- Teste: 52 de integrare + 7 UI (toate trec), cu valori calculate de mână (TVA de plată 120 − 220 = −100; 120 − 40 = 80).

Nu este făcut (D-039, Q-13): generarea declarației TVA în formatul oficial și integrarea **e-Factura** — necesită schema XML oficială și acces SFS (certificat/MSign), pe care nu le am; nu am inventat un format.

**Următorul pas propus:** Etapa 7 — Mijloace fixe (punere în funcțiune, amortizare lunară, casare) sau, dacă e prioritar, integrarea e-Factura după răspunsul la Q-13.

## 2026-11-30 — Etapa 5: Stocuri și vânzări ✅

Realizat:
- Migrarea `0008_stock.sql`: documente de stoc (antet + rânduri), granița secvenței; protecția documentelor contabilizate.
- **Documente**: Recepția mărfurilor și serviciilor (furnizor, contract, gestiune, factura furnizorului, TVA — dedusă pentru plătitori, inclusă în cost pentru neplătitori), Factură/livrare (cumpărător, venit 611.1/611.2/611.3 după tipul articolului, TVA, costul vânzării), Transfer între gestiuni, Casare, Inventariere (scripticul calculat din sold, „Completează din sold”, lipsuri 714.4 / plusuri 612.4). Prețuri cu sau fără TVA.
- **Cost mediu ponderat** (D-033) pe cont + articol + gestionar; **stoc insuficient → refuz** cu numele articolului și cantitățile; **granița secvenței** + Service → Restabilirea secvenței (recontabilizare cronologică) (D-036); avertisment în bara de stare.
- Regulile de contabilizare derivate din înregistrările reale ale bazelor 1C (D-035).
- **Rapoarte**: Situația stocurilor (pe cont, gestiune, articol; cost mediu, valoare), Fișa articolului (intrări/ieșiri cu sold curent), Registrul vânzărilor (facturi fără TVA / TVA / total).
- **Tipărirea facturii** (furnizor + cumpărător cu rechizite, rânduri, TVA, total în litere).
- La alegerea articolului se completează contul, prețul, cota TVA și conturile de venit/cost după tipul articolului (marfă/produs/serviciu/material).
- Meniul **Stocuri și vânzări**, butoanele Recepție / Factură, toate tipurile în „Nou ▾”.
- Teste: 51 de integrare + 6 UI (toate trec), inclusiv ciclul complet cu valori calculate de mână (cost mediu 115 → recalculat 125 după recepția „în trecut”), neplătitor de TVA, prețuri cu TVA.

Limitări: FIFO (Q-05), returul de la cumpărător/către furnizor, adaosul comercial în comerțul cu amănuntul (831), e-Factura (Etapa 6).

**Următorul pas propus:** Etapa 6 — TVA și raportare fiscală (registrele de cumpărări/vânzări, declarația TVA, e-Factura).

## 2026-11-30 — Etapa 4: Banca și Casa ✅

Realizat:
- Migrarea `0007_bank_cash.sql`: extras bancar (antet + rânduri), dispoziții de încasare/plată, ordin de plată; trigger-e care blochează modificarea documentelor contabilizate.
- **Extras bancar**: rânduri de încasare/plată cu cont corespondent și subconto (partener, contract…), nr. ordin de plată, conținut; sold inițial / încasări / plăți / sold final pe contul bancar; extrase **în valută** (243.x) cu cursul introdus sau descărcat de la BNM, suma în lei calculată automat.
- **Dispoziții de încasare și de plată**: casa (241.x, inclusiv valutară), cont corespondent cu subconto, de la cine / cui, temei, anexă, TVA, suma în litere; numerotare separată pentru încasări și plăți; **plata nu poate lăsa casa cu sold negativ** (D-030).
- **Ordin de plată**: plătitor (cont bancar al firmei), beneficiar completat automat din nomenclatorul de parteneri (IBAN, bancă, cod fiscal), sumă în cifre și litere, destinație, urgent (D-031).
- **Tipărire** (D-029): dispoziția de încasare (cu chitanță detașabilă) și de plată, ordinul de plată, actul de verificare, plus butonul „Tipărește” pe toate rapoartele; responsabilii (conducător, contabil-șef, casier) se iau din setările periodice ale firmei la data documentului.
- **Suma în litere** în limba română (`AmountInWords`), cu regulile de gen și „de” (o mie, douăsprezece mii, douăzeci și una de mii, 101 lei, 120 de lei).
- **Rapoarte**: Registrul de casă (pe zile, cu soldul la începutul/sfârșitul zilei), Solduri pe analitică (situația decontărilor cu clienții 221 / furnizorii 521 sau orice cont cu subconto), Act de verificare cu partenerul (pe toate conturile la care partenerul e subconto).
- Interfață: meniul **Banca și casa**, butoane DI / DP / Extras, „Nou ▾” în jurnalul de operații pentru toate tipurile; documentele se deschid din jurnal și din rapoarte în formularul potrivit tipului.
- Teste: 48 de integrare + 5 UI (toate trec), inclusiv scenariul complet bancă → casă → plată → sold insuficient → registru → act de verificare, extras în EUR, ordin de plată, 16 cazuri de sumă în litere.

Limitări: reținerea impozitului pe venit în extrase/dispoziții (D-032), importul extraselor electronice (client-bancă) și registrul de casă pe hârtie cu foi numerotate — în etapele următoare.

**Următorul pas propus:** Etapa 5 — Stocuri și vânzări (recepție, factură/livrare, transfer, inventariere, casare; evaluarea stocurilor CMP/FIFO — vezi Q-05).

## 2026-11-30 — Etapa 3 (nomenclatoare), import 1C 7.7, executabile Windows/Linux ✅

Realizat:
- **Texte corectate:** 363 de denumiri de conturi primesc diacritice (migrarea generată `0004`, D-024); contul 000 → „Cont auxiliar”; bara de instrumente nu se mai suprapune pe ecrane înguste.
- **Nomenclatoare (Etapa 3):** parteneri (cod fiscal, cod TVA, rezident, adrese, IBAN, bancă, conducător…), contracte (partener, dată, valabilitate, valută), conturi bancare ale firmei, angajați, mărfuri și servicii, materiale, cote TVA, plus unități de măsură, subdiviziuni, gestionari, elemente de cheltuieli, tipuri de venituri, impozite, asociați, mijloace fixe (cod + denumire). Liste și formulare generate din descrieri (D-025); toate sunt și valori de subconto.
- **Valute și cursuri:** curs manual și **import automat al cursului oficial BNM** (XML public), cursul valabil la o dată.
- **Conexiune configurabilă din program** (Fișier → Conexiune la baza de date): testare, crearea bazei, salvare în profilul utilizatorului; erorile de pornire nu mai închid programul, se scriu în `crash.log`.
- **Import din 1C 7.7** (Service → Import din 1C 7.7 și `--import-1c` în linie de comandă): constante → firmă, plan de conturi (+ conturile adăugate în 1C), 25 de tipuri de subconto → nomenclatoare, documentele cu înregistrări → documente contabilizate, reconciliere pe conturi cu 1SENTRY (D-026, D-027).
- **Executabile:** `dist/win-x64/ContabilitateEnterprise.exe` și `dist/linux-x64/ContabilitateEnterprise` (autonome, ~100 MB), arhivate în `dist/*.zip|tar.gz` împreună cu `INSTALARE.md`. Linux verificat prin rulare; Windows verificat sub Wine 10 (interfața pornește; autentificarea SCRAM la PostgreSQL nu merge sub Wine din cauza lipsei PBKDF2 în Wine — pe Windows real funcția există).
- **Prima firmă importată:** Alexcon Service SRL din `contabilitate 2012/1C 2019/Alexcon Service 2019` (sursa citită doar; 0 fișiere modificate) în baza de dezvoltare: 1 892 documente, 2 881 înregistrări, 349 obiecte analitice, 0 documente eșuate, rulajele coincid cu 1C pe toate conturile, total Dt = Ct = 22 754 934,96.
- Teste: 30 de integrare (inclusiv importul real al Alexcon, dacă sursa există pe calculator) + 5 UI. Toate trec.

Note:
- Folderul `contabilitate 2012/Alexcon Service/` (rădăcina) conține o bază-șablon goală („FirmaNoastra SRL”); firma reală este în `1C 2019/Alexcon Service 2019` (2018-12 → 2026-10, importată) și în `Alexcon Service/Base _2013` (2014-11 → 2018-12, configurație veche criptată — neimportată; istoricul anterior poate fi adăugat ulterior).
- Avertismentele importului Alexcon: coduri duplicate în „Impozite și taxe” (renumerotate), 2 înregistrări cu sumă zero omise, înregistrări pe conturi valutare fără valută (MDL).

**Următorul pas propus:** Etapa 4 — Banca și Casa (extras bancar, dispoziții de încasare/plată, ordin de plată, registrul de casă), care folosesc partenerii și conturile bancare.

## 2026-11-30 — Etapa 2: planul de conturi și nucleul contabil ✅

Realizat:
- Migrări `0002_accounting.sql` (scheme `acc`, `ref`, `doc`) și `0003_chart_template_rm.sql` (generată de `scripts/gen_chart_seed.py` din CSV-ul extras din 1C: 536 de conturi, 25 de tipuri de subconto). Fiecare firmă nouă primește automat planul de conturi.
- Atributul „cu o singură parte” (`SCHSINGLE`) adăugat în `research/metadata/chart_of_accounts_ro.csv`, citit read-only din Baza Curată Copy (D-019).
- Motorul de postare (`CE.Infrastructure/Accounting/PostingEngine.cs`): o tranzacție — blocare document → perioadă deschisă → construire + validare înregistrări → scriere → rulaje → audit → status. Validări: conturi-grup/inactive, conturi ale altei firme, tipul și existența subconto, valută doar pe conturi valutare (și obligatorie acolo), cantitate doar pe conturi cantitative, max. 2/4 zecimale, extrabilanțiere cu o singură parte, fără corespondență extrabilanțier–bilanțier.
- Protecții în baza de date (trigger-e): înregistrările nu se modifică niciodată și se scriu/șterg doar de motor; nimic în perioade închise; documentele contabilizate și rândurile lor nu se modifică/șterg; `TRUNCATE` interzis.
- Documentul „Operație manuală” (salvare, contabilizare, recontabilizare, anulare, marcare pentru ștergere, storno), numerotare automată pe an.
- Rapoarte: Balanța de verificare (nivel 1–3, extrabilanțiere separat, total Dt = Ct), Fișa contului (cu sold curent, filtru subconto, drill-down la document), Analiza contului (pe conturi corespondente), Registrul jurnal al înregistrărilor (filtre Dt/Ct); copiere în clipboard pentru Excel.
- Service → Recalcularea rulajelor (verifică și repară totalurile din înregistrări).
- Interfață: Plan de conturi (+ formular cont, subconturi noi), Obiecte analitice, Jurnal de operații, formularul Operației manuale (rânduri + editor Dt/Ct cu subconto dependente de cont, „+” pentru obiect analitic nou), cele 4 rapoarte; meniurile Operațiuni / Rapoarte; Ctrl+N, Ctrl+J, Ctrl+B.
- Teste: 25 de integrare (plan, rapoarte cu valori calculate manual, validări, rollback complet, perioade închise, protecții DB, storno, recontabilizare, document în trecut, recalculare, roluri, 30 de contabilizări concurente) + 3 UI headless. Toate trec.

Limitări cunoscute: obiectele analitice sunt deocamdată un nomenclator universal (cod + denumire); atributele specifice (cod fiscal partener, IBAN etc.) vin în Etapa 3. Tipărirea rapoartelor (PDF) nu este încă implementată — doar copiere în clipboard.

**Următorul pas:** Etapa 3 — nomenclatoarele de bază (parteneri și contracte, bănci, valute + curs BNM, cote TVA, unități de măsură, subdiviziuni, gestionari, articole).

## 2026-11-30 — Etapa 1: fundația tehnică ✅

Arhitectura confirmată de utilizator (D-003, D-005 → Acceptate).

Realizat:
- Soluția `ContabilitateEnterprise.sln` (.NET 10): `CE.Platform`, `CE.Application`, `CE.Infrastructure`, `CE.Desktop`, `CE.Tests`, `CE.Desktop.Tests`.
- Migrarea `0001_core.sql` + runner propriu (tranzacție per script, sumă de control, blocare consultativă împotriva rulărilor simultane).
- Servicii: firme (validare, cod fiscal unic între firmele active, blocare optimistă `row_version`, marcare pentru ștergere), setări periodice ale firmei (responsabili cu „valabil de la”), utilizatori/roluri (PBKDF2-SHA256, primul administrator, protecția ultimului administrator, acces pe firme), perioade contabile (închidere monotonă D-015), numerotare documente (atomică, pe an/prefix), jurnal de audit append-only scris în aceeași tranzacție.
- Interfața desktop: autentificare/prim administrator, fereastra principală cu meniu, bară de instrumente (firma curentă, data de lucru), zonă MDI cu ferestre interioare și meniul „Ferestre”, bară de stare (utilizator, firmă, dată de lucru, stare perioadă, bază); liste Firme, Utilizatori, Perioade contabile, Jurnal de audit; formulare Firmă (rechizite + responsabili) și Utilizator; întrebarea „Salvați modificările?” doar la modificări reale.
- Teste: 15 de integrare (PostgreSQL 17 real) + 2 UI headless cu capturi de ecran (`docs/screenshots/`). Toate trec.
- `scripts/dev-db.sh`: PostgreSQL de dezvoltare în Docker (serverul local existent nu este atins).

Amânat explicit: RLS (D-016), import/curs BNM (Etapa 3–4), conturi bancare ale firmei (Etapa 4).

**Următorul pas:** Etapa 2 — planul de conturi RM, motorul de postare, totaluri, Operație manuală, balanța de verificare.

## 2026-11-30 — Etapa 0: cercetare și pregătire ✅

Realizat:
- Inspectat mediul: `contabilitate 2012/` (~95 de infobaze 1C 7.7 DBF, ~45 foldere de firmă + `1C 2019/` + `marina/`), arhive, platforma 1C.
- Identificat formatul: 1C:Предприятие 7.7, configurație moldovenească „Бухгалтерия”, fără registre operative; 6 generații de configurație.
- Decodat integral metadatele configurației 2022 (Baza Curată Copy): 108 constante, 49 nomenclatoare, 82 documente, 68 jurnale, 19 enumerări, 101 rapoarte, 48 procesări, plan de 536 conturi cu 31 tipuri de subconto.
- Extras harta „document → conturi” din cele 162 de module de postare.
- Inventariat toate bazele: ~60 de companii, perioade 2002–2026, volume (max. 168 513 înregistrări).
- Măsurat utilizarea reală a documentelor (37 folosite, 45 nefolosite).
- Exportat planul de conturi RO/RU în CSV.
- Creat structura proiectului și documentația: README, RESEARCH, ARCHITECTURE, DATABASE_SCHEMA, IMPLEMENTATION_PLAN, DECISIONS, QUESTIONS, SOURCES.
- Scripturi de analiză reproductibile: `scripts/analysis/extract_md.py`, `inventory_bases.py`.

Nu s-a scris încă niciun cod de aplicație (conform cerinței).

**Următorul pas:** confirmarea arhitecturii (QUESTIONS Q-01…Q-12), apoi Etapa 1.
