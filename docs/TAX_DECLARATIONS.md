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
- Manual: 020, 030 (anexele 1D, 2D), 050, 060, 0701, 080, 0902, **110 (cota — se confirmă de contabil)**, 130, 1601, 1801, 1802.
- Verificări: 110 necompletat (blocant); 080 > 070; 050 > 040 × 5%; 060 > 040 × 0,2% (blocante); ajustări zero, an fără date (avertismente).

## IPC21 — reținerile la sursă (lunar)

- **Tabelul nr.1, cod 11 (SAL)**: col.4 venitul calculat = salariul brut; col.5 impozitul reținut; col.6 primele CNAM reținute — din calculele de salariu **contabilizate** ale lunii; codul 61 (TOTAL) = codul 11 (celelalte coduri de venit nu sunt calculate de program).
- **Tabelul nr.2**: câte un rând pe angajat — nume, IDNP, CPAS, perioada (angajare/eliberare în cadrul lunii), categoria, tariful (parametrul CNAS al firmei), codul funcției, baza (brutul), indemnizația (0), contribuția CNAS.
- Verificări: IDNP lipsă (blocant); CPAS, categoria, codul funcției lipsă (avertismente — fișa angajatului); CUATM, CAEM, cod CNAS ale firmei lipsă (avertismente).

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

## Formularele neimplementate

IU17, ISAPTI17 au formulare oficiale publicate, dar structura lor nu este încă implementată; SIMM24 și UNIF25 nu sunt publicate pe sfs.md. Ele apar în listă și în calendar (după regimul firmei), iar generarea lor este refuzată cu explicația, fără a inventa rânduri.

## Calendarul fiscal

Pentru anul ales: fiecare declarație așteptată (IRM19 — pe zilele cu evenimente din fișele angajaților) (după regimul fiscal al firmei — TVA12 doar pentru plătitori, ISAPTI17/IU17 doar pentru rezidenții parcurilor IT), perioada, termenul, ultima versiune și starea; cele cu termenul depășit și netransmise apar „ÎNTÂRZIATĂ”. Bara de stare a ferestrei principale anunță termenele din următoarele 10 zile și cele depășite netransmise.

## Transmiterea

Nu există un API public sau o schemă XML publicată pentru versiunile curente (vezi `TAX_FORM_VERSIONS.md`). Fluxul: **Verifică** → **Pregătită** → *transcrierea în sistemul oficial* (butonul **Portal SFS** deschide raportare.gov.md; autentificarea și semnătura sunt ale utilizatorului) → **Transmisă…** cu numărul primit → **Acceptată… / Respinsă…**. Pentru lucru: **Tipărește / PDF** (formular de lucru) și **Export CSV** (boxele și anexele).
