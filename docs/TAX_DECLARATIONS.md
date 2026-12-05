# TAX_DECLARATIONS — modulul declarațiilor fiscale

Meniu: **Rapoarte → Declarații fiscale** → *Lista declarațiilor* / *Calendar fiscal*. Cod: `backend/src/CE.Platform/Tax/TaxForms.cs` (registrul formularelor, boxele, formulele), `backend/src/CE.Infrastructure/Tax/TaxDeclarationService.cs` (generare, verificări, stări), `frontend/CE.Desktop/Views/TaxViews.cs` (ferestrele). Tabel: `tax.declaration` (migrarea 0016). Surse oficiale: `TAX_FORM_VERSIONS.md`.

## Principii

- **Valorile vin din contabilitate**, nu se introduc de mână, cu excepția boxelor pe care programul nu le poate cunoaște (import, taxare inversă, ajustări, restituiri, anexele de ajustare fiscală) — acestea sunt marcate „manual”.
- **Formulele și verificările** sunt cele din instrucțiunile oficiale (nu din presupuneri). Erorile blocante opresc trecerea în „validată” / „pregătită”.
- **Fiecare generare = o versiune nouă**, cu valorile înghețate (JSON). Schimbarea ulterioară a documentelor nu modifică o declarație deja generată; „Recalculează” creează versiunea următoare, iar valorile manuale se preiau.
- **„Arată sursa sumei”**: fiecare boxă calculată păstrează documentele din care provine; dublu-clic deschide lista lor, iar de acolo documentul. La VEN12, 0101/0102 trimit la balanța de verificare a anului.
- **Programul nu transmite nimic** către SFS și nu marchează o declarație ca transmisă fără referința primită de utilizator din sistemul oficial.

## Stări

`draft` Ciornă → `generated` Generată → `validated` Validată intern (fără erori blocante) → `ready` Pregătită pentru transmitere → `submitted` Transmisă (cu referința SFS introdusă) → `accepted` Acceptată / `rejected` Respinsă. O declarație transmisă nu se mai modifică (și trigger-ul bazei de date o protejează); modificarea se face prin **Corectare** — versiune nouă de tip „corectare”, iar cea transmisă devine `corrected` (Înlocuită).

Drepturi: `tax.generate` (contabil, contabil-șef, salarizare), `tax.validate` și `tax.submit` (contabil-șef, administrator), `tax.view` (inclusiv manager, auditor).

## TVA12 — Declarația privind TVA (lunar)

| Boxa | Sursa în program |
|---|---|
| 1 / 2 | registrul livrărilor: baza și TVA la cota 20% |
| 3 / 4 | registrul livrărilor: cotele reduse (8% și alte cote > 0) |
| 5 | livrările la cota 0% (scutite cu drept de deducere) |
| 6 | rândurile facturilor marcate „Scutit de TVA” (fără drept de deducere) |
| 7–11, 13.1, 16–18, 24 | manual (importul, taxarea inversă, ajustările, avansurile, restituirea nu sunt ținute separat) |
| 12 | 1 + 3 + 5 + 6 |
| 13 | 2 + 4 + 8 + 11 |
| 14 / 15 | registrul procurărilor: valoarea fără TVA și TVA spre deducere (0 pentru neplătitori) |
| 19 | boxa 23 a declarației precedente (la prima generare a perioadei); se poate adăuga boxa 24 nerestituită |
| 20 | 15 + 17 + 18 + 19 |
| 21 | 13 − 20, doar dacă pozitiv |
| 22 | = boxa 10 |
| 23 | 20 − 13 − 24, doar dacă pozitiv |

Anexe: **TVA FACT** (facturile primite: c/f furnizor, data, seria, numărul, valoarea fără TVA, TVA — din recepții, „Factura furnizorului”) și **TVA LIVR** (facturile eliberate — din facturile de vânzare, „Factura fiscală”). Seria = literele de la începutul numărului.

Verificări blocante (instrucțiunea, pct.8): perioada în viitor; 12 ≠ 1+3+5+6; 13 ≠ 2+4+8+11; 20 ≠ 15+17+18+19; rânduri din anexe fără cod fiscal, dată, serie sau număr; în plus, boxa 24 peste excedent. Avertismente: neplătitor de TVA; TVA din operații manuale/import (diferența contului 534 față de registre — de reflectat în 11/17/18); notele registrelor; documente necontabilizate în lună.

## VEN12 — impozitul pe venit (anual)

- **0101** = rulajul net al clasei 6 în an; **0102** = rulajul net al clasei 7, fără 731 (cheltuiala cu impozitul pe venit) — în ambele se exclud înregistrările de închidere prin 351.
- Formulele: 010 = 0101 − 0102; 040 = 010 + 020 − 030; 070 = max(040 − 050 − 060; 0); 100 = pierderea (partea negativă); 0901 = 070 − 080; 090 = 0901 − 0902; 120 = 090 × 110 / 100; 150 = 120 − 130; 160 = 1601; 170 = 150 − 160; 180 = 1801 + 1802; 190 = max(150 − 160 − 180; 0); 200 = max(160 + 180 − 150; 0).
- Manual: 050, 060, 0701, 080, **110 (cota — se confirmă de contabil)**, 1801, 1802. Rândurile **0902, 130 și 140** vin din anexele 4D și 6D (D-081).
- **Rândurile 020, 030 și 1601 se calculează din anexe** (D-079), fiecare anexă fiind o filă separată în fereastra declarației:
  - **Anexa 1D** (ajustarea veniturilor): toate rândurile formularului, cu col.2 (contabilitatea financiară), col.3 (scopuri fiscale) și col.4 = col.3 − col.2; 020 = totalul col.4 (pct.52). Unde formularul tipărește „0” în col.3, col.3 lipsește (e 0). Rândurile 0202, 0203 și 0208 nu se completează (pct.33, 34, 40) și nu apar.
  - **Anexa 1.1D** (donarea activelor): mărfuri, mijloace fixe, alte active; col.4 = maximul dintre valoarea contabilă / neamortizată și valoarea de piață; totalul trece în 1D rândul 0207 col.3 (pct.53).
  - **Anexa 2D** (ajustarea cheltuielilor): rândurile 0301–03046, aceeași regulă de coloane; 030 = totalul col.4 (pct.101). Rândul 0304 vine din 2.1D.
  - **Anexa 2.1D** (reprezentanța): 03041 = rândul 0101, 03042 = rândul 020, 03043 = suma lor; limita de **0,75%** este cea tipărită în formular (pct.102¹); 03045 = cheltuielile efective (manual); 03046 = minimul dintre 03045 și limită → 2D rândul 0304 (pct.102²–102³).
  - **Anexa 7D** (impozitul achitat în străinătate, coloana „Total”): 16012, 16013, 16018 manual; 16015 = 090; 16017 = 150; 16020 = minimul dintre 16018 și 16019 → rândul 1601 (pct.119–128).
- **Anexele cu rânduri introduse de contabil** (D-081) — fila are butoanele „Adaugă rând / Modifică / Șterge rândul”, rândul TOTAL, iar rândurile se preiau în versiunea următoare ca valorile manuale:
  - **Anexa 4D** (venitul scutit, nota la rândul 0902): col.1 codul facilității (Nomenclatorul — Ordinul IFPS nr.1080/2012, se introduce de contabil; programul nu are nomenclatorul), col.2 legea, col.3 venitul scutit; col.4 = col.3 × **12%** (cota generală numită în pct.116⁴). Totalul col.3 → **0902**, totalul col.4 → **140** (informativ, nu intră în 150–200). Exemplul din instrucțiune: 10 000 → 1 200.
  - **Anexa 6D** (facilitățile din impozit, nota la rândul 130): col.1 codul, col.2 legea, col.3 impozitul de la care se determină facilitatea, col.4 procentul facilității (100% − procentul perceput, pct.118⁴); col.5 = col.3 × col.4 / 100; totalul col.5 → **130**. Exemplul din instrucțiune: 12 000 × 25% = 3 000.
  - **Anexa 10D** (impozitul repartizat pe subdiviziuni): col.2 codul subdiviziunii, col.3 codul localității, col.4 suma (repartizarea după art.84 — salariați sau venit în perioada precedentă — o face contabilul); totalul col.4 trebuie să fie egal cu rândul 170 (pct.139).
  - **Anexa 8D** (impozitul de achitat în rate în anul următor) are rânduri fixe: 2 metode × 4 termene (25.03, 25.06, 25.09, 25.12), manual; programul nu prognozează.
- **Ce nu face programul** în anexe: nu completează din contabilitate coloanele financiare (delegații, amenzi, reprezentanța etc. se introduc manual, pentru că planul de conturi nu le separă sigur); nu păstrează codul țării din 7D (16011) și nu calculează coloanele pe țări; anexele 3D, 9D (persoane fizice / întreprinzători individuali) și 5D („nu se completează”, pct.117) nu sunt implementate; nu verifică codurile facilităților cu nomenclatorul IFPS 1080/2012 (nu este în program).
- Verificări: 110 necompletat (blocant); 080 > 070; 050 > 040 × 5%; 060 > 040 × 0,2% (blocante); 7D: impozit străin fără venit străin, venitul străin peste 090 (blocante); ajustări zero, an fără date, reprezentanța peste limită, codul țării din 7D (avertismente); 4D/6D fără codul facilității sau fără lege, 0902 > 0901, procentul 6D în afara (0; 100], 130 > 120, 10D fără codurile subdiviziunii/localității sau cu totalul ≠ 170 (blocante); 10D completată când 170 este zero, 8D necompletată când există impozit (avertismente).

## IPC21 — reținerile la sursă (lunar)

- **Tabelul nr.1, cod 11 (SAL)**: col.4 venitul calculat = salariul brut; col.5 impozitul reținut; col.6 primele CNAM reținute — din calculele de salariu **contabilizate** ale lunii; codul 61 (TOTAL) = suma tuturor codurilor (D-080).
- **Celelalte coduri ale Tabelului nr.1** (21 DOB, 22 DOB BA, 31 PL, 32 PL s), 41 FOL, 42 DIV a), 43 RCS a), 44 ROY, 45 NOR, 46 PUB, 47 LIV, 48 CSM, 49 DON pf), 491 AGRAC, 51–56 nerezidenți): col.4 venitul și col.5 impozitul reținut se introduc **manual** (programul nu are documente pentru aceste plăți); la codul 32 col.5 nu există (X în formular); col.6 doar la codul 11. **Suma de control** = col.5 codul 61 − col.5 (codurile 41–49, 491), ca în formular.
- **Tabelul nr.1.1** (dividende din profitul 2023–2025, art.87 alin.(11) CF) — filă separată: col.3 profitul până la impozitare și col.4 dividendele (manual); col.5 prorata = col.4 / col.3 rotunjită la două zecimale (instrucțiunea); col.6 = rândul 170 din VEN12 al anului (preluat automat dacă declarația există, modificabil); col.7 = col.5 × col.6.
- Neimplementate: anexa la Tabelul nr.1 (repartizarea pe subdiviziuni) și bifele „recalculare după control” / „corectarea datelor persoanei asigurate”.
- **Tabelul nr.2**: câte un rând pe angajat — nume, IDNP, CPAS, perioada (angajare/eliberare în cadrul lunii), categoria, tariful (parametrul CNAS al firmei), codul funcției, baza (brutul), indemnizația (0), contribuția CNAS.
- Verificări: IDNP lipsă (blocant); CPAS, categoria, codul funcției lipsă (avertismente — fișa angajatului); CUATM, CAEM, cod CNAS ale firmei lipsă (avertismente); col.5 > col.4 la un cod de venit, dividende în Tabelul nr.1.1 fără profitul din col.3, Tabelul nr.1.1 completat de un rezident al parcului IT (blocante); venit fără impozit reținut, dividende fără Tabelul nr.1.1, col.6 a Tabelului 1.1 necompletată (avertismente).

## IRM19 — drepturile sociale și medicale aferente raporturilor de muncă (pe evenimente)

Sursa: anexa nr.3 (formularul) și anexa nr.4 (modul de completare) la Ordinul MF nr.126 din 04.10.2017; clasificatoarele din anexele nr.7, 8 și 9 ale aceluiași ordin (D-075).

- **Nu este lunară.** Informația se prezintă în cel mult **10 zile lucrătoare** de la data din ordin (angajare, modificare / încetare, concediu de îngrijire a copilului, concediu paternal). Termenul se socotește din ziua următoare. Declarația se generează pentru o zi sau un interval: *Declarație nouă → IRM19 → ZZ.LL.AAAA[-ZZ.LL.AAAA]*.
- **Înscrierile din fișele angajaților** (Nomenclatoare → Angajați):
  - **angajare:** data angajării în interval → col.8 = codul „IRM19: raporturile de muncă la angajare” (01 / 05; 06 / 07 pentru militari), col.10 = data angajării;
  - **eliberare:** data eliberării în interval → col.8 = 02 (08 pentru militari), col.9 = „IRM19: motivul eliberării”, col.10 = data eliberării;
  - **funcție cu drept la pensie în condiții speciale:** col.11 și col.12 — pe rândul angajării, dacă are aceeași dată, altfel pe un rând separat;
  - **CPAS:** din fișă, sau „0” dacă lipsește (instrucțiunea, col.4).
- **Înscrierile manuale** (fila „Înscrierile IRM19” → *Adaugă înscriere*): categoria 157 / 158 / 165 cu perioada (col.5–7), suspendarea 03 / 09 și anularea ei 04 / 10, alte modificări. Ele se păstrează la *Recalculează*.
- **Verificări blocante** (instrucțiunea, pct.8):
  - IDNP lipsă;
  - CPAS invalid;
  - coduri care nu există în anexele 7, 8, 9;
  - col.9 lipsă la încetare sau completat fără cod de încetare;
  - col.5–7 incomplete sau completate pentru angajări / eliberări;
  - col.10 sau col.12 lipsă;
  - datele de contact ale firmei (telefon / e-mail) lipsă.
- **Avertismente:**
  - cod CNAS sau subdiviziunea SFS lipsă;
  - interval fără evenimente;
  - termen expirat;
  - aceeași înscriere prezentă deja într-o altă informație IRM19.
- **Calendarul:** fiecare zi cu angajări, eliberări sau funcții speciale din fișe apare cu termenul ei și cu starea ultimei informații IRM19 care o cuprinde.
- **Ce nu face programul:**
  - nu scade sărbătorile legale din cele 10 zile lucrătoare (se socotesc luni–vineri);
  - nu ține un registru al ordinelor sau concediilor (concediile se introduc manual);
  - nu verifică codurile funcțiilor din col.11 (clasificatorul CNAS nu este în program).

## IALS21 — nota de informare anuală privind salariul și impozitul reținut

Sursa: anexele nr.1 (formularul), nr.2 (modul de completare) și nr.3 (clasificatorul codurilor țărilor) la Ordinul MF nr.95 din 30.07.2020. Formularul este în redacția Ordinului nr.119/2021; modul de completare a fost modificat prin Ordinul nr.103/2024, care permite și angajaților IT scutirile din col.8–12 (D-076).

- **Câte o înscriere pe angajat**, cu sursa de venit **SAL**, din calculele de salariu **contabilizate** ale lunilor anului:
  - **col.2** — IDNP;
  - **col.4** — codul fiscal al soțului (soției), doar dacă angajatul are scutirea pentru soț;
  - **col.6** — brutul;
  - **col.7** — codul țării, gol pentru cetățenii RM;
  - **col.8–11 (P, M, Sm, N)** — scutirea lunară din calculul salariului, defalcată după fișa angajatului și parametrii lunii;
  - **col.13** — totalul scutirilor;
  - **col.14** — primele CNAM reținute;
  - **col.16** — impozitul reținut.
- **Rândul TOTAL și suma de control** (= totalul col.16) sunt boxele din fila „Formularul”.
- **Anexa „persoanele întreținute”** se completează din codurile fiscale ale persoanelor întreținute, trecute în fișa angajatului.
- **Câmpuri noi în fișa angajatului** (migrarea 0018): cetățenia (codul de 3 litere), codul fiscal al soțului (soției), codurile persoanelor întreținute.
- **Verificări blocante:**
  - IDNP lipsă;
  - scutirea pentru soț fără codul soțului (col.4);
  - mai puține coduri de persoane întreținute decât în scutire;
  - cod de țară care nu e în anexa nr.3;
  - col.13 ≠ col.8–12;
  - suma de control ≠ totalul col.16.
- **Avertismente:**
  - CUATM, CAEM sau subdiviziunea SFS lipsă;
  - an fără salarii;
  - scutirea din calculul salariului nu corespunde fișei actuale, deci defalcarea trebuie verificată.
- **Termenul:** 25 ianuarie al anului următor. Sursa e presa fiscală (monitorul.fisc.md), nu un text oficial citit; trebuie confirmat cu art.92 din Codul fiscal.
- **Ce nu face programul:**
  - col.6 este venitul **calculat** pe lunile anului; salariul din decembrie plătit în ianuarie se verifică manual;
  - col.12 (H) = 0, pentru că nu se disting persoanele întreținute cu dizabilități;
  - col.15 = 0, pentru că nu se calculează contribuții individuale CNAS;
  - nu tratează alte surse de venit decât SAL, zilierii sau taxiurile.

## IU17 — impozitul unic al rezidenților parcurilor IT (lunar)

Sursa: anexa nr.1 (formularul) și anexa nr.2 (modul de completare) la Ordinul MF nr.135 din 06.11.2017, în redacția publicată pe sfs.md (formular aplicabil din decembrie 2024) — D-077.

| Cod / rând | Sursa în program |
|---|---|
| 011 col.3 | rulajul net creditor al contului **611** în lună, fără închiderea prin 351 (instrucțiunea, pct.9¹); „Arată sursa sumei” deschide documentele |
| 012 col.3 | manual — ajustarea venitului din vânzări (art.226²³ alin.(1)) |
| 010 col.3 / col.6 | 011 + 012; impozitul = col.3 × **7%** (cota tipărită în formular) |
| 020 col.3 | angajații din fișe cu contract activ cel puțin o zi în lună (angajați până la sfârșitul lunii, neeliberați înainte de începutul ei) |
| 020 col.4 | manual — salariul mediu lunar pe economie prognozat; se preia din declarația lunii precedente a aceluiași an |
| 020 col.6 | col.3 × col.4 × **30%** |
| 030 col.6, suma de control | maximul dintre 010 col.6 și 020 col.6 |
| Anexă rând 1–3, col.3 | venitul din vânzări al lunii (= 010 col.3), venitul din activitățile permise în parc (manual), ponderea % |
| Anexă rând 1–3, col.4 | aceleași de la începutul anului: 611 de la 1 ianuarie + ajustările (012) din declarațiile IU17 precedente ale anului + ajustarea lunii; rândul 2 manual |

- Fișa firmei are câmpul nou **„Codul rezidentului parcului IT”** (migrarea 0019).
- **Verificări blocante:**
  - codul rezidentului lipsă;
  - salariul mediu (020 col.4) necompletat;
  - 010 ≠ 011 + 012;
  - 030 nu este maximul dintre 010 și 020;
  - rândul 2 al anexei mai mare decât rândul 1.
- **Avertismente:**
  - firma nu are regimul „parc IT”;
  - CUATM, CAEM sau subdiviziunea SFS lipsă;
  - rândul 2 al anexei necompletat;
  - numărul salariaților din fișe diferă de numărul angajaților din calculul salariului al lunii.
- **Ce nu face programul:**
  - nu știe ce venituri provin din activitățile permise de art.8 al Legii parcurilor IT (rândul 2 al anexei e manual);
  - col.4 a anexei pornește de la 1 ianuarie, nu de la data dobândirii statutului de rezident în anul curent;
  - nu verifică vreun prag al ponderii, pentru că nu am citit pragul în textul legii.


## ISAPTI17 — nota de informare a rezidentului parcului IT (anuală)

Sursa: anexa nr.3 (formularul) și anexa nr.4 (modul de completare) la Ordinul MF nr.135 din 06.11.2017, PDF-urile publicate pe sfs.md (22.12.2022) — D-078. Formularul are 5 coloane, rândul „Total” (doar col.4) și suma de control (= totalul col.4).

| Coloana / rubrica | Sursa în program |
|---|---|
| Antet: denumirea, codul fiscal, CAEM, codul rezidentului parcului, CUATM, subdiviziunea SFS, anul | fișa firmei (Organizații → Date fiscale); anul = perioada declarației |
| col.1 Nr. crt. | numerotare consecutivă |
| col.2 Codul fiscal al angajatului | IDNP din fișa angajatului |
| col.3 Numele și prenumele | fișa angajatului |
| col.4 Suma venitului din plățile salariale | salariul **brut** din calculele de salariu contabilizate ale lunilor anului |
| col.5 Nr. de luni de activitate în parc | numărul lunilor anului cu salariu calculat (brut ≠ 0) |
| Total col.4, suma de control, numărul de înscrieri | totalurile înscrierilor |

- **Verificări blocante:**
  - codul rezidentului parcului lipsă;
  - IDNP (col.2) lipsă sau nu are 13 cifre;
  - col.5 nu este între 1 și 12;
  - suma de control diferă de totalul col.4.
- **Avertismente:**
  - firma nu are regimul „parc IT”;
  - CUATM, CAEM sau subdiviziunea SFS lipsă;
  - nu există salarii contabilizate în an.
- **De confirmat de contabil:**
  - **termenul**: formularul și modul de completare nu îl indică; programul propune 25 martie a anului următor;
  - col.4 cere plățile *efectuate*; programul ia salariul **calculat** (brut), ca la IALS21, deci plățile făcute în ianuarie pentru decembrie nu sunt mutate între ani;
  - col.5 numără lunile cu salariu calculat, nu și lunile fără plăți în care angajatul a lucrat la rezidentul parcului.

## Formularele neimplementate

ISAPTI17 au formulare oficiale publicate, dar structura lor nu este încă implementată; SIMM24 și UNIF25 nu sunt publicate pe sfs.md. Ele apar în listă și în calendar (după regimul firmei), iar generarea lor este refuzată cu explicația, fără a inventa rânduri.

## Calendarul fiscal

Pentru anul ales: fiecare declarație așteptată (IRM19 — pe zilele cu evenimente din fișele angajaților) (după regimul fiscal al firmei — TVA12 doar pentru plătitori, ISAPTI17/IU17 doar pentru rezidenții parcurilor IT), perioada, termenul, ultima versiune și starea; cele cu termenul depășit și netransmise apar „ÎNTÂRZIATĂ”. Bara de stare a ferestrei principale anunță termenele din următoarele 10 zile și cele depășite netransmise.

## Transmiterea

Nu există un API public sau o schemă XML publicată pentru versiunile curente (vezi `TAX_FORM_VERSIONS.md`). Fluxul: **Verifică** → **Pregătită** → *transcrierea în sistemul oficial* (butonul **Portal SFS** deschide raportare.gov.md; autentificarea și semnătura sunt ale utilizatorului) → **Transmisă…** cu numărul primit → **Acceptată… / Respinsă…**. Pentru lucru: **Tipărește / PDF** (formular de lucru) și **Export CSV** (boxele și anexele).
