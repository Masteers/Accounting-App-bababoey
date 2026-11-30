# SOURCES — ce surse au fost analizate și ce s-a reutilizat

Toate sursele au fost deschise **doar pentru citire**. Niciun fișier din `contabilitate 2012/` nu a fost modificat, mutat sau dezarhivat în loc.

| Sursă | Metodă | Ce s-a extras | Unde |
|---|---|---|---|
| `contabilitate 2012/baza_curata - Copy2018 - Copy/1Cv7.MD` | OLE read-only (`olefile`), decodare „Main MetaData Stream” | Toate metadatele configurației 2022 | `research/metadata/*.md`, `metadata.json` |
| idem, fluxuri `TypedText/Transact_*` (deflate raw) | Decomprimare în directorul temporar al sesiunii (nu în proiect) | **Doar rezumat**: conturile folosite și textele de conținut ale înregistrărilor pe document | `research/metadata/posting_map_raw.md` |
| idem, `1Cv7.DD` | text cp1251 | Structura tabelelor DBF și a indecșilor | `docs/RESEARCH.md` §2.3 |
| idem, `1SACCS.DBF` | `dbfread` read-only | Planul de conturi cu denumiri RO/RU, tip, valutar, cantitativ, subconto, „cu o singură parte” (`SCHSINGLE`, adăugat în Etapa 2) | `research/metadata/chart_of_accounts_ro.csv` → `migrations/0003_chart_template_rm.sql` |
| `Tehmari Grup TVA/1SACCS.DBF`, `1SENTRY.DBF` | `dbfread` read-only (Etapa 2) | Confirmarea că 1C înregistrează conturile `SCHSINGLE` cu o singură parte (ex. 951.1) | D-019 |
| `Alexcon Service/Base _2013/`, `Tehmari Grup TVA/` (`1Cv7.DD`, `1SACCS`, `1SENTRY`, `1SJOURN`, `SC*.DBF`) | importatorul C# read-only, în teste (Etapa 10) | Structura generațiilor vechi; verificarea importului (rulaje, solduri la o dată) | D-053…D-057 |
| idem, `PLANUL GENERAL DE CONTURI CONTABILE.doc`, `СоответствиеСчетов.xls` | `catdoc`, `xls2csv` (citire) | Confirmarea planului RM și a corespondenței 2013→2014 | menționat în RESEARCH |
| `contabilitate 2012/baza_curata/` | DD comparat | Structura identică cu Copy 2022 | RESEARCH §2.1 |
| Toate cele ~95 de infobaze (inclusiv `1C 2019/*`, `marina/*`) | `scripts/analysis/inventory_bases.py` | Companie, cod fiscal, perioade, număr documente/înregistrări/conturi/parteneri/angajați | `research/companies/bases_inventory.{md,json}` (**confidențial**) |
| Bazele generației noi (1SJOURN) | script ad-hoc (statistică) | Frecvența de utilizare a fiecărui tip de document | RESEARCH §2.4 |
| `1C 2019/Alexcon Service 2019/*.DBF` | Importatorul `OneC77Importer` (C#, `FileAccess.Read`) | Firma Alexcon Service SRL: constante, conturi, 18 nomenclatoare, 1 892 documente / 2 881 înregistrări → baza de dezvoltare; verificat: 0 fișiere sursă modificate | `docs/PROGRESS.md` |
| `1C 2019/{Academia Piticilor 2019, Hit Service SRL, Ok Desert SRL}/1SENTRY.DBF` | citire (Etapele 5, 8) | Perechile de conturi ale documentelor de stoc și salarizare | D-035, D-047 |
| `1Cv77.zip` | listare conținut | Binare platformă 1C 7.7 | **neutilizat** (proprietar) |
| `baze_2026.reg`, `1Cv7.CFG`, `1cv7flt.lst` | citire | Setări UI ale clientului 1C | fără valoare pentru proiect |
| Arhive `.rar/.7z` | nedeschise | — | vezi Q-11 |
| Web (Etapa 8): angajatori.md/ro/calculator-salariu, finexpert.md, salarii.md/modificari-taxe-si-scutiri-salarii-2026, stiri.md, monitorul.fisc.md (scutiri personale) | căutare | Valorile implicite ale parametrilor de salarizare — NEOFICIALE, de verificat | `core.payroll_param` (sursa „DE VERIFICAT”) |
| Web: MF RM, monitorul.fisc.md, infostart.ru, buh.ru | căutare | Context legal plan de conturi; confirmarea structurii DBF | RESEARCH §7 |

## Ce NU a fost reutilizat
- Codul sursă 1C (module) al configurației — doar studiat ca specificație funcțională (D-011).
- Binarele platformei 1C, DLL-urile (FormEx, v7plus, UserDef etc.).
- Datele companiilor nu au fost copiate în proiect, cu excepția inventarului sumar (denumire, cod fiscal, statistici).

## Limitări
- Metadatele generațiilor 2007–2019 (MD criptat „%w”) nu au fost decodate; ID-urile constantelor vechi (12=denumire, 13=cod fiscal, 14=cod TVA, 15=adresă juridică) au fost identificate empiric din valori.
- Formularele de dialog și machetele de tipărire (MXL) nu au fost încă analizate în detaliu.
- Denumirile românești ale tipurilor de subconto (`acc.subconto_kind.name_ro`) sunt traduceri proprii ale denumirilor 1C (păstrate în `name_1c`); denumirile conturilor sunt cele din configurație (fără diacritice, cum apar în sursă). Contul 111 apare în sursă ca grup fără subconturi — păstrat ca atare.
