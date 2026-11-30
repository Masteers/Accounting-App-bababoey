# RESEARCH — Analiza surselor și a platformei 1C:Предприятие 7.7

> Etapa 0 (cercetare). Data: 2026-11-30.
> Convenție: **[IDENTIFICAT]** = fapt verificat direct în fișierele analizate; **[PROPUNERE]** = interpretare / recomandare proprie; **[CUNOAȘTERE]** = cunoștințe generale despre platforma 1C 7.7, neconfirmate în fișiere.

---

## 1. Mediul de lucru

| Cale | Conținut | Observații |
|---|---|---|
| `Contabilitate 2026/contabilitate 2012/` | Sursa principală: ~45 foldere de companii, 1C 7.7, format DBF | Read-only. Este „Contabilitatea 2012” din cerință. |
| `contabilitate 2012/baza_curata/` | Baza curată (config 2018, fără documente, constante „FirmaNoastra SRL”) | |
| `contabilitate 2012/baza_curata - Copy2018 - Copy/` | **„Baza Curată Copy”** — config 2022 (cea mai nouă), fără documente | Sursa principală de metadate. Constantele conțin datele Divas SRL. |
| `contabilitate 2012/1C 2019/` | 40 de baze active 2018–2026 (config nouă) | 2,4 GB |
| `contabilitate 2012/marina/` | 12 baze 2015–2021 (config intermediară) | 976 MB |
| `contabilitate 2012/*.rar, *.7z` | Arhive de backup (2013, 2017, 2019) | Nedezarhivate (sunt copii ale unor foldere deja prezente). |
| `contabilitate 2012/1Cv77.zip` | Binarele platformei 1C 7.7 (Windows) | Proprietar — NU se folosește. |
| `contabilitate 2012/baze_2026.reg` | Export registry Windows al listei de baze 1C | Doar setări UI/imprimantă. |
| `Documents/contabilitate 2012.rar` (935 MB) | Arhivă a întregului folder | Neanalizat (duplicat). |
| `Documents/Codex/` | Foldere goale (work/outputs) din sesiuni anterioare | Fără conținut relevant. |

Inventarul complet pe baze: [`research/companies/bases_inventory.md`](../research/companies/bases_inventory.md).

## 2. Ce sunt bazele găsite [IDENTIFICAT]

Fiecare folder de companie este o **infobază 1C:Предприятие 7.7 în format DBF (xBase/FoxPro)**:

- `1Cv7.MD` — configurația (fișier OLE compound): metadate, module (cod 1C), formulare, machete de tipărire.
- `1Cv7.DD` — **dicționarul de date**: corespondența tabel DBF ↔ obiect de metadate, câmpurile și indecșii (text cp1251).
- `*.DBF/*.CDX` — datele și indecșii. Codificare **cp1251**.
- `ExtForms/*.ert` — rapoarte/procesări externe; `*.mxl` — machete de tipărire; `NEW_STRU/` — copie a configurației la ultima restructurare.

### 2.1 Generații de configurație

Toate bazele derivă din **aceeași configurație locală moldovenească de tip „Бухгалтерия”** (doar componenta Contabilitate, **fără registre operative** — secțiunea `Registers` din metadate este goală).

| Generație | Mărime MD | Bazele | Metadate |
|---|---|---|---|
| 2003 (COMP) | 0,96 MB | 1 | text clar |
| 2007 | 6,7 MB | 13 | criptate („%w”) |
| 2013 | 8,3 MB | ~20 | criptate |
| 2015–2019 | 6,9–9,6 MB | ~15 | criptate |
| 2018 | 12,59 MB | ~12 | criptate |
| **2022** | **12,22 MB** | ~30 (inclusiv Baza Curată Copy) | **text clar — decodată integral** |

Structura tabelelor (DD) dintre `baza_curata` (2018) și `baza_curata - Copy2018 - Copy` (2022) este **identică**.

### 2.2 Conținutul configurației 2022 (decodat) [IDENTIFICAT]

Extras cu `scripts/analysis/extract_md.py` în `research/metadata/`:

| Obiect | Număr | Fișier |
|---|---|---|
| Constante | 108 | `constants.md` |
| Справочники (nomenclatoare) | 49 | `catalogs.md` |
| Документы | 82 | `documents.md` |
| Журналы документов | 68 | `journals.md` |
| Перечисления | 19 | `enums.md` |
| Rapoarte | 101 | `reports.md` |
| Procesări | 48 | `reports.md` |
| Plan de conturi | 1 plan, 536 conturi, mască `###.##.##` | `chart_of_accounts.md`, `chart_of_accounts_ro.csv` |
| Tipuri de subconto | 31 | `subconto_kinds.md` |
| Module de contabilizare (Transact) | 162 | rezumat în `posting_map_raw.md` |
| Registre operative | **0** | — |

**Planul de conturi** corespunde **Planului general de conturi contabile al R. Moldova (Ordinul MF nr. 119/2013, în vigoare din 2014)** — clasele 1–9, cu denumiri **ruse (SCHIM)** și **române (atribut `НаименованиеРум`, câmpul SP9780)**. Conturile au: tip activ/pasiv/activ-pasiv, flag valutar, flag cantitativ, până la **3 subconto** (analitice). Există și fișierul `PLANUL GENERAL DE CONTURI CONTABILE.doc` (textul planului în română) și `СоответствиеСчетов.xls` (corespondența cont vechi → cont nou la trecerea din 2014).

**Nomenclatoare principale:** Контрагенты (parteneri), Договора (contracte, subordonat partenerului), Номенклатура (mărfuri/servicii), Материалы, МБП (obiecte de mică valoare), ОсновныеСредства (mijloace fixe), НематериальныеАктивы, Сотрудники (angajați), Подотчетники (titulari de avans/gestionari — folosit și ca „loc de depozitare”), Подразделения, Банки / БанкиМолдовы, Валюты, СтавкиНДС, Налоги, Фонды, ЭлементыЗатрат, Доходы, ЕдиницыИзмерения, ШтрихКоды, Автомобили, Должности, Иждивенцы etc.

**Constante (date firmă):** НазваниеОрганизации, ФискальныйКод, ФискальныйКодНДС, IDNO, ЮрАдрес, ПочтАдрес, ОсновнойБанк, КодБанка, РасчетныйСчет (IBAN), Руководитель, ГлавныйБухгалтер, Кассир, СтатусПлательщикаНДС, СтатусРезидента, Район/КодРайона (inspectoratul fiscal), plus cote/parametri pentru salarii (CNAS, CNAM, scutiri) și setări contabile.

### 2.3 Mecanismul de contabilizare găsit [IDENTIFICAT]

Tabele DBF ale componentei „Contabilitate” (din `1Cv7.DD`):

| Tabel | Rol | Câmpuri cheie |
|---|---|---|
| `1SJOURN` | Jurnalul comun al tuturor documentelor | IDDOC, IDDOCDEF (tip), DATE+TIME, DOCNO, CLOSED (contabilizat), ISMARK (marcat pentru ștergere) |
| `DHnnnn` / `DTnnnn` | Antet / parte tabelară a fiecărui tip de document | IDDOC, LINENO, SPnnnn |
| `1SOPER` | Operația contabilă a documentului (1:1) | DOCID, DESCR, SUM |
| `1SENTRY` | Înregistrări contabile (проводки) | DOCID, NUMBER, ACCDTID, ACCKTID, SUM N(14,2), CURRID, CURSUM, AMOUNT N(16,4), DTSC0..2 / KTSC0..2 (subconto debit/credit cu tipul VDTSCn), SP210 (conținut), SP297 (nr. jurnal) |
| `1SACCS` | Planul de conturi | SCHKOD, SCHIM, ACTIVE, SCHV, SCHKOL, ISFOLDER, LEVEL, SC0..2 (tipuri subconto) |
| `1SBKTTL` / `1SBKTTLC` | Solduri și rulaje precalculate pe perioadă, cont, valută, subconto | DATE (perioadă), ACCID, OBDT/OBKT, SD |
| `1SCORENT` | Corespondențe corecte (validare) | |
| `1STOPER` | Operații tipice (șabloane) | |
| `1SCONST` | Constante, **periodice** (istoric pe dată) | ID, DATE, VALUE (fragmentat pe PARTNO) |
| `1SCRDOC` | Legături între documente (selecții după partener etc.) | |
| `1SBLOB` | Texte lungi | |

**Postarea (проведение):** fiecare tip de document are un modul `Transact` cu procedura `ОбработкаПроведения`, care parcurge rândurile, apelează `Операция.НоваяПроводка()`, setează `Дебет.Счет`, `Кредит.Счет`, subconto-urile, suma, valuta, cantitatea și `СодержаниеПроводки`, apoi `ЗаписатьПроводки()`. La repostare, mișcările vechi sunt șterse și regenerate. Harta document → conturi folosite (extrasă automat) este în `research/metadata/posting_map_raw.md`. Exemple:

- **ПоступлениеТМЦ** (recepție mărfuri/servicii): Dt cont stoc (subconto: articol, gestionar, cotă TVA) — Ct cont datorie (partener, contract); TVA deductibilă 534.2; adaos comercial 831; cheltuieli de achiziție 713.3; conturi extrabilanțiere 824.
- **ТовароТрансНакл** (livrare/factură fiscală): venit 611.x, cost 711.x/714.1, descărcare stoc 217.x/211.1, adaos 831, TVA colectată 534.4, creanțe 221.1, avansuri 523.1/225.2 — 16 tipuri de înregistrări.
- **ЗарплатаНачисление / ЗарплатаВыплата**: 531.1 (salarii), 533.1.1 (CNAS), 534.2.1 (impozit pe venit), 544.2.x, 961 (rezerve concedii), 226.x (avansuri).
- **ОбработкаБанка / ПриходныйОрдер / РасходныйОрдер**: 242.x (cont bancar), 241.x (casă), 960 (extrabilanțier pentru impozitul reținut la sursă).

### 2.4 Utilizarea reală a documentelor [IDENTIFICAT]

Statistică pe cele ~33 de baze active din generația nouă (număr de documente / număr de baze care îl folosesc):

| Document | Docs | Baze |
|---|---|---|
| ОбработкаБанка (extras bancar) | 10 060 | 31 |
| ПоступлениеТМЦ (intrări) | 7 761 | 30 |
| ТовароТрансНакл (factură/livrare) | 6 677 | 28 |
| Операция (operație manuală) | 2 811 | 32 |
| ПриходныйОрдер (dispoziție de încasare) | 1 481 | 17 |
| ЗарплатаВыплата / ЗарплатаНачисление | 964 / 855 | 22 / 23 |
| ОбработкаБанкаВал (bancă valută) | 956 | 12 |
| КнигаПродаж / КнигаПокупок (registre TVA) | 924 / 705 | 26 / 26 |
| ТабельРабВремени (pontaj) | 787 | 21 |
| ЧекККМ, ФискОтчет (casă de marcat) | 707 / 518 | 5 / 6 |
| НачислениеИзносаОС (amortizare) | 700 | 15 |
| Форма29, РасходныйОрдер, DeclaratieTVA, АвансовыйОтчет, TL13, РасчетОтпускных, ЗакрытиеКвартала ... | sub 500 | |

45 din 82 de tipuri de documente **nu sunt folosite deloc** în bazele noi (ex. ДоговорКомиссии, АктРазделки, documentele pentru anvelope, ИнвентаризационнаяОпись). Aceasta permite prioritizarea.

### 2.5 Companii identificate [IDENTIFICAT]

~60 de entități distincte (SRL, SA, II, GȚ, notari, AO), identificate din constantele fiecărei baze (denumire, cod fiscal/IDNO). Lista completă cu perioade, număr de documente și înregistrări: `research/companies/bases_inventory.md`.

Observații de calitate a datelor:
- Numele folderului **nu corespunde întotdeauna** firmei: `Bistritkaea` = Tehmari Grup SRL; `Tagriol impex` = un birou notarial; `Yinsane Technologies SRL/Base _2013` = Amelion Consulting SRL; `ulei` = Adjes Prim SRL; `Serghei` = un birou notarial; `1C 2019/Yinsane Technologies` și mai multe „baza_curata” conțin constantele Divas SRL fără documente.
- **Date eronate** în documente: 0707-12-31, 2029, 2036, 2121 (erori de introducere).
- **Copii duplicate** ale aceleiași firme (ex. Hit Service SRL ×3, Power IT ×2, Ok Desert ×2, Tehmari ×4 în generații diferite).
- Constante trunchiate/incomplete în unele baze (ex. „Smart Laboratory Pro SRL SRL”).
- Baza cea mai mare: `Tehmari Grup TVA` — 50 312 documente, 168 513 înregistrări.

> Fișierele din `research/companies/` conțin date reale ale clienților (denumiri, coduri fiscale). Sunt tratate ca **confidențiale**, nu se publică și nu se trimit în servicii externe (vezi `.gitignore`).

## 3. Platforma 1C:Предприятие 7.7 — concepte de reprodus [CUNOAȘTERE + confirmat în fișiere]

| Concept 1C 7.7 | Ce înseamnă | Echivalent propus |
|---|---|---|
| **Конфигурация / Метаданные** | Descrierea declarativă a tuturor obiectelor aplicației (constante, nomenclatoare, documente, jurnale, registre, plan de conturi, rapoarte), cu ID numeric unic | Registru de metadate în cod + tabel `md_object` (versiune schemă) |
| **Константы** | Valori unice, opțional **periodice** (istoric pe dată) | Tabel `company_setting` cu valabilitate `valid_from` |
| **Справочники** | Liste ierarhice (grupuri/elemente), cod + denumire, atribute (unele periodice), proprietar (subordonare), marcare pentru ștergere | Tabele per nomenclator + coloane comune (`code`, `name`, `parent_id`, `is_group`, `owner_id`, `is_marked`) |
| **Документы** | Antet + parte tabelară; număr unic pe perioadă; dată+oră (ordonare strictă); stare contabilizat/necontabilizat; marcaj ștergere | `document` (jurnal comun) + tabele antet/linii per tip |
| **Журналы документов** | Vederi care grupează mai multe tipuri de documente, cu coloane comune și filtru pe interval | Vederi SQL + configurație UI |
| **Проведение** | Procedura care transformă documentul în mișcări (înregistrări contabile/registre). Repostarea șterge și regenerează mișcările | Motor de postare tranzacțional, handler per tip de document |
| **Операция + Проводки** | Fiecare document contabilizat are o operație cu N înregistrări Dt/Ct, sumă, valută, cantitate, până la 3 subconto pe fiecare parte | `accounting_operation` + `accounting_entry` |
| **План счетов** | Conturi ierarhice cu tip A/P/AP, valutar, cantitativ, subconto | `account` + `account_subconto` |
| **Виды субконто** | Tipuri de analitică (referință la nomenclator/enumerare) | `subconto_kind` |
| **Итоги (1SBKTTL)** | Solduri și rulaje precalculate pe lună, recalculabile | `account_balance` pe perioadă, actualizat în aceeași tranzacție |
| **Точка актуальности итогов / период** | Data până la care totalurile sunt calculate; perioada contabilă curentă | `accounting_period` cu stări Open/Closed |
| **Последовательность документов** | Ordonare cronologică strictă (dată + oră + ID), cu repostare în lanț | Coloane `doc_date` + `doc_time` + `seq`; serviciu de repostare |
| **Отчеты / Обработки** | Rapoarte (Balanța — ОборотноСальдоваяВедомость, Cartea Mare — ГлавнаяКнига, Fișa contului — КарточкаСчета, Analiza contului, Jurnal-order, Șahmatka) și procesări (repostare, ștergere marcate, import curs BNM, e-Factura) | Modul rapoarte pe interogări SQL + export |
| **Interfață** | Meniu principal pe categorii, bară de instrumente, ferestre MDI, liste cu tabel, formulare de document cu antet + tabel, butoane OK/Înregistrează/Închide, „Ctrl+Enter” pentru postare | UI desktop clasic MDI |
| **Права / Пользователи** | Utilizatori și seturi de drepturi (UserDef) | Utilizatori, roluri, permisiuni |

## 4. Diferențe principale: sistemul existent vs. sistemul dorit

| Aspect | 1C 7.7 actual | Contabilitate_Enterprise (propus) |
|---|---|---|
| Multi-companie | **o bază separată per firmă** (~95 de foldere, duplicate) | o singură bază de date, `company_id` pe toate datele |
| Stocare | DBF fără tranzacții reale, risc de corupere | PostgreSQL, ACID, chei străine |
| Bani | N(14,2) | NUMERIC(18,2) (+ NUMERIC(18,4) cantități, NUMERIC(18,6) cursuri/prețuri) |
| Editarea documentelor postate | permisă (repostare cu ștergerea istoricului) | blocată; anulare/corectare cu păstrarea versiunilor și jurnal de audit |
| Perioade | „interdicție de editare” pe dată | perioade explicite Open/Closed per companie |
| Audit | jurnal 1cv7.mlg (text) | tabel de audit append-only |
| Limbă | interfață rusă, denumiri conturi RU+RO | interfață română (RU opțional) |
| Evidență operativă stocuri | doar contabilă (cantitativ pe cont + subconto) | contabilă + registru de stocuri dedicat (planificat) |

## 5. Ce poate fi reutilizat

| Element | Cum | Licență / observații |
|---|---|---|
| Planul de conturi RO/RU, tipuri A/P, flag valutar/cantitativ, subconto | `research/metadata/chart_of_accounts_ro.csv` → seed | Planul de conturi este act normativ public (MF RM) |
| Structura nomenclatoarelor (atribute) | ca **referință funcțională** pentru proiectarea tabelelor | Re-proiectare, nu copiere |
| Lista documentelor și corespondențele de conturi | ca specificație funcțională a regulilor de postare | Logica este re-scrisă; codul 1C NU se copiază |
| Rapoartele (lista + structura cerută de legislație: Bilanț, SPP, TVA, IPC18, BASS/REV5, CON5...) | ca listă de cerințe | |
| Datele reale ale companiilor | **migrare** ulterioară (cu acordul utilizatorului) prin importator DBF → PostgreSQL | Date confidențiale ale clienților |
| Enumerările (forme de plată, tipuri de salarii, cote TVA) | seed | |

## 6. Ce trebuie construit de la zero

Totul la nivel de cod: platforma (metadate, motor de postare, totaluri, perioade, audit, drepturi), interfața MDI clasică, toate documentele și rapoartele, importatorul din DBF, gestiunea operativă a stocurilor, versiunea/istoricul documentelor, exporturile fiscale actuale (e-Factura, SFS).

## 7. Surse externe

- Ministerul Finanțelor RM — [Planul general de conturi contabile (PDF)](https://www.mf.gov.md/sites/default/files/legislatie/Planul%20general%20de%20conturi%20contabile.pdf); Ordinul MF nr. 119 din 06.08.2013, în vigoare din 01.01.2014, modificat ulterior.
- Monitorul Fiscal FISC.md — [Planul general de conturi contabile pentru practicieni](https://monitorul.fisc.md/practice_accounts/planul_general_de_conturi_contabile_pentru_contabili_practicieni.html).
- Infostart — [Просмотр структуры таблиц баз данных 1С 7.7](https://infostart.ru/public/15302/), [DD 1CViewer](https://infostart.ru/public/18530/) (structura DBF descrisă de fișierul .DD — confirmat direct în `1Cv7.DD`).
- buh.ru — [discuție despre 1SENTRY.DBF](https://buh.ru/forum/forum18375/topic93370/).
- Sursa primară de adevăr a fost însă **conținutul bazelor** (DD, metadate decodate, module de postare), nu articolele.

> Documentarea online despre 1C 7.7 este fragmentată (forumuri, Infostart). Nu există o specificație oficială publică a formatului MD/DBF; concluziile de mai sus sunt verificate direct pe fișiere.
