# IMPLEMENTATION_PLAN — plan etapizat

> Fiecare etapă se încheie cu: aplicație funcțională, teste verzi, `PROGRESS.md` actualizat, confirmarea utilizatorului înainte de etapa următoare.
> Prioritățile documentelor sunt bazate pe utilizarea reală măsurată în bazele existente (RESEARCH §2.4).

## Etapa 0 — Cercetare și arhitectură ✅
Analiza surselor, extragerea metadatelor, inventarul companiilor, arhitectura și schema propuse.

## Etapa 1 — Fundație tehnică ✅ (2026-11-30)
- Soluția .NET, structura de proiecte, CI local (build + teste), PostgreSQL (docker sau local), runner de migrări.
- Schema `core`: company, company_setting (periodic), accounting_period, utilizatori/roluri, audit, numerotare.
- Shell desktop Avalonia: fereastra MDI, meniu principal, bară de instrumente, bară de stare, selector companie + dată de lucru, temă clasică.
- **Rezultat:** se poate crea/edita o companie, utilizatori, deschide ferestre.

## Etapa 2 — Planul de conturi și nucleul contabil ✅ (2026-11-30)
- Seed plan de conturi RM (din `research/metadata/chart_of_accounts_ro.csv`), tipuri de subconto.
- Tabele `acc.*`, motor de postare, totaluri lunare, validări (Dt/Ct, perioadă, subconto), recalculare totaluri.
- Document **Operație manuală** (Операция) — permite deja contabilitate completă manual.
- Rapoarte de bază: **Balanța de verificare** (ОборотноСальдоваяВедомость), **Fișa contului** (КарточкаСчета), **Registrul jurnal** (ОтчетПоПроводкам), **Analiza contului**.
- Teste: echilibru, perioade închise, rollback, repostare, consistența totalurilor.

## Etapa 3 — Nomenclatoare de bază și parteneri ✅ (2026-11-30; marcarea pentru ștergere și căutarea incluse; liste ierarhice — încă nu)
Parteneri + contracte, bănci, valute + curs BNM, cote TVA, unități de măsură, subdiviziuni, gestionari/depozite, articole (mărfuri/servicii/materiale). Liste ierarhice, selecție F4, marcare ștergere, căutare.

## Etapa 4 — Banca și Casa ✅ (2026-11-30; fără reținerea impozitului pe venit și fără import client-bancă — D-032)
Extras bancar (ОбработкаБанка), Dispoziție de încasare/plată (ПриходныйОрдер/РасходныйОрдер), Ordin de plată (tipărire), versiuni valutare; Registrul de casă, raport pe bancă, fișa partenerului, **situația creanțelor și datoriilor**, act de verificare (АктСверки).

## Etapa 5 — Stocuri și vânzări ✅ (2026-11-30; CMP; fără FIFO, retururi, adaos comercial 831)
Recepție (ПоступлениеТМЦ), Factură fiscală/livrare (ТовароТрансНакл), Transfer (НаклНаПеремещение), Inventariere, Casare; registru de stocuri, cost (CMP/FIFO), adaos comercial (831); rapoarte: Situația stocurilor, Fișa articolului, Raport material.

## Etapa 6 — TVA și raportare fiscală ✅ parțial (2026-11-30): registre + calcul + control; declarația oficială și e-Factura — după Q-13
Registrul vânzărilor/cumpărărilor, Declarația TVA, integrare e-Factura (import/export), alte anexe.

## Etapa 7 — Mijloace fixe și obiecte de mică valoare ✅ mijloace fixe (2026-11-30); OMVSD — prin operație manuală (D-043)
Punere în funcțiune, amortizare lunară, casare; МБП.

## Etapa 8 — Salarii și personal ✅ calcul + plată (2026-11-30); concedii, medicale, IPC18/REV5 — după D-048
Angajați, pontaj, calcul salarii, concedii, indemnizații medicale, rețineri (impozit pe venit, CNAM), contribuții CNAS, plata salariilor, rapoarte IPC18/REV5 etc. (cotele parametrizate pe perioadă).

## Etapa 9 — Închiderea perioadei și situații financiare ✅ (2026-11-30; structură configurabilă — formularele oficiale de configurat)
Închiderea conturilor (ЗакрытиеСчетов / ЗакрытиеКвартала), diferențe de curs, **Bilanț**, **Situația de profit și pierdere**, Cartea mare, Șahmatka, Jurnal-order.

## Etapa 10 — Import din 1C 7.7 ✅ (2026-12-01): configurația 2022 și generațiile vechi (prin 1Cv7.DD), istoric complet sau solduri inițiale la o dată, baze mari (COPY în loturi), reconciliere automată
Importator DBF → PostgreSQL: companie, nomenclatoare, plan de conturi (cu conturile analitice adăugate de utilizatori), solduri inițiale la o dată aleasă; opțional istoric complet. Raport de reconciliere (balanța din 1C vs. balanța importată).

## Etapa 11+ — Extinderi
API web, rapoarte personalizabile, operații tipice configurabile, producție/calculație, POS/case de marcat, backup/arhivare, multi-limbă.

## Riscuri principale
| Risc | Atenuare |
|---|---|
| Legislația fiscală RM se schimbă (cote, formulare) | parametri periodici în `company_setting`/tabele de cote, nu constante în cod |
| Volum mare de documente (Tehmari: 50k docs) | totaluri lunare, indexuri, teste de performanță pe date importate |
| Logica de postare complexă (ТовароТрансНакл: 16 tipuri de înregistrări) | handler-e testate unitar, comparare cu înregistrările reale din 1C pe date importate |
| Interpretarea greșită a configurației vechi | fiecare regulă validată cu utilizatorul (contabil) |
