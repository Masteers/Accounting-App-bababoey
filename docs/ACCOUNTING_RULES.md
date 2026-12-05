# ACCOUNTING_RULES — regulile contabile implementate

Toate regulile sunt luate din înregistrările reale ale bazelor 1C 7.7 analizate (citite doar) sau din deciziile documentate (`DECISIONS.md`); acolo unde o regulă nu a putut fi verificată, este marcată „de verificat”.

## Principii comune

- **Partidă dublă:** fiecare înregistrare are un cont debitor, unul creditor și o singură sumă → debitul și creditul sunt egale prin construcție; balanța verifică totalurile.
- **Motorul de postare** (`PostingEngine`): scrie înregistrările și rulajele lunare într-o singură tranzacție; recontabilizarea șterge întâi efectele vechi (nu dublează); triggerele bazei de date interzic înregistrări scrise altfel.
- **Imutabilitate:** documentul contabilizat nu se modifică; se anulează contabilizarea (dacă perioada e deschisă), se corectează, se recontabilizează — sau se face **storno**. Perioadele închise nu se mai modifică (închidere monotonă).
- **Suma documentului** este cea calculată de document (factura = valoarea cu TVA), nu suma înregistrărilor (D-065).

## Documente

| Document | Înregistrări (cont implicit, configurabil în document) | Sursa regulii |
|---|---|---|
| Factură de achiziție | Dt 217.1 / 211.x (stoc, cu articol + gestiune, cantitate) Ct 521.1 (furnizor); TVA Dt 534.4 Ct 521.1 (plătitor) | Hit Service, Ok Desert (D-035) |
| Factură de vânzare | Dt 221.1 Ct 611.x (venit), TVA Dt 221.1 Ct 534.4; costul Dt 711.x Ct 217.1 la **cost mediu ponderat** | idem; CMP (D-033) |
| Transfer între depozite | Dt 217.1 (gestiunea de destinație) Ct 217.1 (sursa), la cost mediu | D-034 |
| Casarea stocurilor | Dt 714.x Ct 217.1 la cost mediu | D-035 |
| Inventariere | plus: Dt 217.1 Ct 612.4; lipsă: Dt 714.4 Ct 217.1 | D-035 |
| Extras bancar | pe rânduri: încasare Dt 242.x Ct cont corespondent; plată Dt cont corespondent Ct 242.x (comisioane, transferuri, taxe — prin contul corespondent ales) | Alexcon, Tehmari |
| Dispoziție de încasare / plată | Dt 241.x Ct corespondent / Dt corespondent Ct 241.x; plata nu poate depăși soldul casei (D-030) | idem |
| Ordin de plată | fără înregistrări (document de tipar; plata se înregistrează din extras) | D-031 |
| Mijloace fixe | punere în funcțiune, amortizare liniară (713.x / 124.x), ieșire | Alexcon (D-040 … D-042) |
| Salarii | Dt 711/713 Ct 531.1 (brut); Dt 711/713 Ct 533.1.1 (CNAS); Dt 531.1 Ct 534.2.1 (impozit); Dt 531.1 Ct 533.2 (CNAM); plata Dt 531.1 Ct 241/242/244.2 | D-047; cotele = parametri „de verificat” (D-044, D-045) |
| Închiderea perioadei | 6xx/7xx → 351; opțional 351 → 333.1/333.2; transferul 333 → 332 | Alexcon, profitul 2019 verificat (D-049) |
| Operație manuală | înregistrările introduse de utilizator, validate (conturi-frunză, analitica cerută de cont, cantitate/valută doar unde contul le ține) | — |

## Stocuri

Cost mediu ponderat pe cont + articol + gestiune, la data documentului; stocul nu poate deveni negativ; un document introdus „în trecut” marchează secvența, iar **Restabilirea secvenței** recontabilizează ieșirile în ordine (D-036).

## Retururi și corecții

Nu există documente dedicate (configurația 1C analizată nu le are, D-066): se folosesc **storno** (documentul invers din jurnal) sau operația manuală, până la stabilirea regulilor cu contabilul (Q-15).

## Jurnale

Fiecare document aparține unui singur jurnal (achiziții, vânzări, bancă, casă, gestiune, operații contabile, mijloace fixe, salarii) după tipul lui; documentele importate din 1C — după tipul 1C confirmat de înregistrări; restul la „neclasificate” (D-067).
