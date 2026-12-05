# ARCHITECTURE — Contabilitate_Enterprise

> Status: **PROPUNERE — așteaptă confirmarea utilizatorului**. Nimic din acest document nu este implementat încă.

## 1. Principii

1. **Reproducem mecanismele 1C 7.7, nu doar aspectul**: metadate → nomenclatoare/documente → postare → înregistrări contabile cu subconto → totaluri → rapoarte.
2. **Separare strictă pe straturi**: UI ↔ servicii de aplicație ↔ domeniu (reguli contabile) ↔ persistență.
3. **Integritate contabilă garantată de server**: Dt = Ct, perioade închise, documente postate imutabile — impuse în domeniu **și** prin constrângeri/trigger-e în baza de date.
4. **Multi-companie nativ** într-o singură bază de date.
5. **Extensibil**: documente și rapoarte noi se adaugă ca module, fără a modifica nucleul.
6. **Istoric complet**: audit append-only, versiuni ale documentelor, storno în loc de ștergere.

## 2. Alegerea tehnologiei

### 2.1 Variante comparate

| Criteriu | A. **.NET 8 (C#) + Avalonia + PostgreSQL** | B. Web: ASP.NET Core/Node API + React (UI stil Windows) + PostgreSQL | C. Python + Qt (PySide6) + PostgreSQL |
|---|---|---|---|
| Aspect desktop clasic, ferestre MDI, grile rapide, tastatură | Foarte bun (control complet asupra stilului, DataGrid nativ) | Bun, dar MDI în browser e artificial; navigare cu tastatura mai greu de făcut ca în 1C | Foarte bun |
| Cross-platform (utilizatorul lucrează pe Linux; firmele folosesc Windows) | Da (Windows/Linux/macOS) | Da (browser) | Da |
| Tipuri decimal exacte | `decimal` nativ (128 biți) | JS nu are decimal nativ → risc | `Decimal` (mai lent) |
| Tranzacții, ORM matur | EF Core + Npgsql / Dapper | Da | SQLAlchemy |
| Multi-utilizator | Client desktop + server PostgreSQL (ca 1C client-server); API opțional mai târziu | Nativ | Ca A |
| Mentenanță pe termen lung, tipare statice | Puternică | Medie | Mai slabă |
| Experiență existentă pe mașină | `~/.dotnet`, `MyAvaloniaApp`, PostgreSQL + pgAdmin deja instalate | node instalat | — |

### 2.2 Recomandare: **Varianta A**

- **Limbaj/platformă:** C# / .NET 8 LTS (sau .NET 10 LTS dacă e disponibil la start).
- **UI:** Avalonia UI 11, temă proprie „Classic” (inspirată de Windows 2000/XP clasic, culori 1C 7.7), fereastră principală MDI cu meniu, bare de instrumente, bară de stare, ferestre copil (liste, formulare, rapoarte).
- **Baza de date:** PostgreSQL 16+ — `NUMERIC`, tranzacții serializabile la nevoie, trigger-e, Row-Level Security, JSONB pentru metadate/setări.
- **Acces date:** EF Core pentru CRUD + Dapper/SQL pentru rapoarte și motorul de totaluri.
- **Migrări:** fișiere SQL versionate (`migrations/`) aplicate de un runner propriu sau DbUp — SQL explicit, revizuibil.
- **Teste:** xUnit + Testcontainers (PostgreSQL real în teste).
- **Rapoarte/tipărire:** generator propriu de „tabel-document” (analog MXL) cu export PDF (QuestPDF) și XLSX (ClosedXML).

Cuplajul este astfel încât să se poată adăuga ulterior un **API ASP.NET Core** (pentru web/mobil/integrări) peste același strat de aplicație, fără rescriere.

## 3. Straturi și proiecte (.NET solution)

```
backend/
  src/
    CE.Platform/          # „platforma”: metadate, identificatori, numerotare, perioade, audit, drepturi
    CE.Accounting/        # plan de conturi, subconto, operații, înregistrări, totaluri, motor de postare
    CE.Domain/            # entități business: companii, nomenclatoare, documente (fără UI, fără SQL)
    CE.Modules.*/         # module funcționale: Banca, Casa, Stocuri, Parteneri, Salarii, MijloaceFixe, TVA
    CE.Reports/           # rapoarte (balanță, cartea mare, fișa contului, bilanț...)
    CE.Infrastructure/    # PostgreSQL (EF Core/Dapper), migrări, import DBF 1C 7.7
    CE.Application/       # servicii de aplicație (use-cases), tranzacții, validări
  tests/
frontend/
  CE.Desktop/             # Avalonia: shell MDI, liste, formulare, jurnale, rapoarte
```

> Stare Etapa 1: există `CE.Platform`, `CE.Application`, `CE.Infrastructure`, `CE.Desktop` (+ teste); celelalte proiecte apar din Etapa 2. Stack efectiv: .NET 10, Avalonia 11.3, Npgsql + Dapper (D-013).

Dependențe permise: `Desktop → Application → (Domain, Accounting, Modules, Reports) → Platform`; `Infrastructure` implementează interfețele din `Application`. UI nu accesează niciodată direct baza de date.

## 4. Nucleul de tip 1C

### 4.1 Metadate
Fiecare tip de obiect (nomenclator, document, jurnal, raport) are un **descriptor** declarat în cod (C#), înregistrat într-un `MetadataRegistry`: identificator, sinonim RO/RU, atribute, parte tabelară, numerotare, jurnale din care face parte, formulare. Descriptorul generează automat: liste, formulare de selecție, coloane în jurnale, drepturi. Tabelul `md_object` din baza de date păstrează versiunea schemei.

> Decizie: metadate **declarate în cod + tabele tipizate**, nu un motor complet generic EAV (vezi `DECISIONS.md`, D-004).

### 4.2 Documente și ciclul de viață

```
Draft ──Write──► Saved ──Post──► Posted ──Unpost──► Saved
                    │                 │
                    └─MarkDelete──► Marked ──(admin purge)──► Deleted (doar fără referințe)
Posted în perioadă închisă → modificare interzisă → document de corecție/storno.
```

- `Post` (Проведение): într-o **singură tranzacție**: verifică perioada deschisă → validează documentul → apelează handler-ul de postare → scrie operația + înregistrările → verifică Dt=Ct și corespondențele → actualizează totalurile → scrie auditul → marchează `posted`. Orice eroare → rollback complet.
- `Unpost` / repostare: permise doar în perioadă deschisă și doar cu drept; versiunea anterioară a documentului și a înregistrărilor se păstrează în istoric.
- Ordinea cronologică: (dată, oră, secvență). Inserarea unui document „în trecut” marchează documentele ulterioare care depind de stocuri/costuri pentru **repostare în secvență** (analog „последовательность документов”).

### 4.3 Motorul de postare

```csharp
interface IPostingHandler<TDoc> {
    void Validate(TDoc doc, PostingContext ctx);
    void Post(TDoc doc, PostingContext ctx);   // ctx.Entries.Add(Dt(...), Ct(...), sum, qty, currency, subconto...)
}
```
`PostingContext` oferă: `AccountByCode("611.1")`, citire solduri/stocuri la data documentului, cursuri valutare, setări firmă la data documentului (constante periodice), buffer de înregistrări. Handler-ul **nu** scrie direct în baza de date.

Reguli de postare: inițial în cod (testabile unitar); ulterior, pentru documentele simple, **șabloane configurabile** (operații tipice — analog `1STOPER`).

### 4.4 Totaluri
`account_balance` (pe companie, lună, cont, valută, subconto1..3) actualizat incremental la postare/anulare. Procedură de **recalculare completă** (analog „пересчет итогов”) și verificare de consistență. Rapoartele citesc totalurile + rulajele zilei curente.

### 4.5 Perioade contabile
Per companie: lunile au stare `Open` / `Closed`; închiderea lunii/anului (documentele de închidere — ЗакрытиеСчетов, ЗакрытиеКвартала) rulează proceduri care generează înregistrări de închidere. Redeschiderea: doar administrator, auditată.

### 4.6 Securitate și audit
Utilizatori + roluri + permisiuni pe obiect/acțiune/companie; parole hash (Argon2id); PostgreSQL RLS pe `company_id`; `audit_log` append-only (cine, când, ce, valoare veche/nouă în JSONB); rol de bază de date fără drept de DELETE pe tabelele contabile.

## 5. Interfața (inspirată din 1C 7.7)

- **Fereastra principală**: meniu `Fișier | Editare | Operații | Nomenclatoare | Documente | Jurnale | Rapoarte | Servicii | Ferestre | Ajutor`, meniuri de domeniu (`Banca`, `Casa`, `Stocuri`, `Salarii`, `Mijloace fixe`, `TVA`, `Raportare`), bară de instrumente cu iconițe, selector de companie și **data de lucru**, bară de stare.
- **Ferestre copil MDI**: liste/jurnale (grile cu sortare, filtru pe interval, căutare rapidă, iconițe de stare: postat / nepostat / marcat), formulare de document (antet + parte tabelară + subsol cu totaluri, butoane `Tipărire`, `OK`, `Înregistrează`, `Închide`), selecție din nomenclator (F4), ierarhie grupe/elemente.
- **Tastatură ca în 1C**: Ins (nou), F9 (copiere), F2/Enter (deschidere), Del (marcare ștergere), Ctrl+Enter (postare), F4 (selecție), Ctrl+F3 (filtru), Ctrl+Tab între ferestre.
- **Fereastra „Înregistrări document”** (Движения документа) și **„Structura subordonării”** pentru fiecare document.
- Limba: română (resurse localizate; rusa opțional).

## 6. Import din 1C 7.7

Modul `CE.Infrastructure.Import1C77`: citește read-only `1Cv7.DD` + DBF (cp1251), mapează ID-urile base-36, constantele periodice (fragmente PARTNO), conturile (SCHKOD → cod normalizat), subconto (VDTSCn + DTSCn), documentele (1SJOURN + DH/DT) și înregistrările (1SENTRY). Primul obiectiv: import **solduri inițiale + nomenclatoare**; al doilea: import istoric complet (opțional) pentru rapoarte comparative.
