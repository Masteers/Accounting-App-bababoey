# VAT_RULES — regulile de calcul al TVA

Calculul este centralizat în `StockDocument.Recalculate()` (`backend/src/CE.Platform/Documents/Stock.cs`) și rulează **identic în interfață și pe server** (serverul recalculează la salvare; valorile trimise de interfață nu sunt crezute pe cuvânt). Bani: `decimal` / `numeric(18,2)`, rotunjire la 2 zecimale, „la jumătate în sus” (`MidpointRounding.AwayFromZero`).

## Pe rând

- **Prețuri fără TVA** (implicit): `suma = round(cantitate × preț, 2)`; `TVA = round(suma × cota / 100, 2)`; `total = suma + TVA`.
- **Prețuri cu TVA** (bifa „Prețurile includ TVA”): `brut = round(cantitate × preț, 2)`; `TVA = round(brut × cota / (100 + cota), 2)`; `suma = brut − TVA`.
- **Scutit de TVA** (bifa pe rând): cota 0 și TVA 0, rândul intră la „scutite fără drept de deducere” (TVA12 boxa 6); **cota 0%** (fără bifa de scutire) intră la „scutite cu drept de deducere” (boxa 5).
- Cota implicită a rândului = cota din fișa articolului (nomenclatorul **Mărfuri și servicii**, câmpul „Cota TVA”); nu se aplică automat o cotă unică tuturor produselor. Cotele se pot schimba pe fiecare rând (inclusiv direct în celula „TVA %”).
- Recalcularea are loc la orice modificare de cantitate, preț, cotă, scutire sau a bifei „Prețurile includ TVA”.

## Pe document

`VatByRate()` grupează rândurile pe cotă (și separat scutirile): **baza și TVA pentru fiecare cotă** — afișate sub tabelul facturii („Bază TVA 20% … TVA 20% …; Bază TVA 8% …”) și pe forma de tipar; aceleași sume ajung în registrele TVA și în TVA12.

## Cine deduce

- Plătitorul de TVA înregistrează TVA de la furnizor pe 534.4 (Dt) — TVA spre deducere (TVA12 boxa 15).
- Neplătitorul include TVA în costul bunurilor (D-037); TVA12 boxa 15 = 0.
- Registrele semnalează procurările cu TVA de la furnizori fără cod TVA în nomenclator (avertisment, nu blocare — dreptul de deducere se verifică de contabil).

## Istoricul cotelor

Cotele sunt date pe articol (fișa articolului) și pe rândul documentului: documentele vechi își păstrează cota cu care au fost emise; schimbarea cotei unui articol se aplică doar documentelor noi. Nomenclatorul **Cote TVA** păstrează cotele folosite. Cotele legale aplicabile (standard, reduse) se stabilesc de contabil conform Codului fiscal în vigoare — programul nu le presupune.

## Ce nu este calculat automat

Importul de bunuri/servicii, taxarea inversă, avansurile, ajustările (art.98, 116, 102 alin.(4)) — se introduc în boxele manuale ale TVA12 (vezi `TAX_DECLARATIONS.md`).
