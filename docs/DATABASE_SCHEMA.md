# DATABASE_SCHEMA — schema bazei de date (PostgreSQL)

## A. Schema implementată (stare la 2026-12-01, migrările 0001–0019)

Sursa de adevăr sunt fișierele din `migrations/` (aplicate automat la pornire, fiecare într-o tranzacție, cu sumă de control). Bani `numeric(18,2)`, cantități `numeric(18,4)`, cursuri `numeric(18,6)` — fără `float`.

| Schemă | Tabel | Rol |
|---|---|---|
| `core` | `company`, `user_company`, `company_setting` | firme (rechizite, țară, localitate, CUATM, CAEM, cod CNAS, codul rezidentului parcului IT (0019), data înregistrării, activă, regim fiscal, valuta funcțională), accesul utilizatorilor, setări periodice (conducător, contabil-șef, casier) |
| `core` | `app_user`, `role`, `user_role` | utilizatori (PBKDF2), roluri și drepturi |
| `core` | `accounting_period`, `numerator` | perioade închise (monoton), numerotarea documentelor pe tip/an |
| `core` | `currency`, `currency_rate`, `payroll_param` | valute și cursuri BNM, parametrii de salarizare periodici |
| `acc` | `chart_template`, `account`, `account_subconto`, `subconto_kind` | planul de conturi (șablon RM + planul firmei), tipurile de analitică |
| `acc` | `entry`, `turnover` | înregistrările contabile (un rând = Dt/Ct/sumă, cu analitică, valută, cantitate) și rulajele lunare |
| `acc` | `report_line` | structura configurabilă a situațiilor financiare |
| `ref` | `analytic` | identitatea oricărui obiect analitic (cod, denumire, marcare pentru ștergere) |
| `ref` | `counterparty`, `contract`, `bank_account`, `employee`, `item`, `vat_rate`, `fixed_asset`, `accountable` | atributele tipizate ale nomenclatoarelor (1:1 cu `ref.analytic`); `accountable` = gestiuni/depozite: tip, persoană responsabilă, adresă (0014); `employee` are și CPAS, categoria, codul funcției (0016) și câmpurile IRM19 — `employment_code`, `dismissal_reason`, `special_function_code`, `special_function_date` (0017), cele IALS21 — `citizenship`, `spouse_fiscal_code`, `dependents_codes` (0018) |
| `doc` | `document` | antetul comun al **tuturor** documentelor: `id`, `company_id`, `doc_type`, `number`, `doc_date`, `status` (draft/posted), `is_marked_deleted`, `comment`, `total`, `reverses_document_id`, `created_at`, `created_by`, `posted_at`, `posted_by`, `row_version` |
| `doc` | `manual_operation_line` | rândurile operațiilor manuale / importate |
| `doc` | `bank_statement` + `bank_statement_line`, `cash_order`, `payment_order` | banca (contul contabil + contul bancar al firmei, rânduri de încasare/plată) și casa (casieria = contul 241.x) |
| `doc` | `stock_doc` + `stock_doc_line`, `stock_sequence` | facturi de achiziție și vânzare, transfer, casare, inventariere; granița secvenței de stoc |
| `doc` | `asset_line`, `payroll_header` + `payroll_line`, `closing_header` | mijloace fixe, salarii, închiderea perioadei |
| `tax` | `declaration` | declarațiile fiscale: formular, versiunea formularului, perioadă, versiune, stare, tip (primară/corectare), boxe (JSON, cu sursa și documentele), anexe, verificări, referința SFS; declarațiile transmise sunt protejate de trigger (0016) |
| `audit` | `log` | jurnalul de audit (append-only, protejat de trigger) |

**Integritate.** Toate legăturile sunt chei străine (partener, articol, gestiune, cont, document). Antetele și rândurile documentelor contabilizate sunt protejate de triggere (`doc.guard_document`, `doc.guard_lines`): se modifică doar după anularea contabilizării, iar înregistrările se scriu doar de motorul de postare (`ce.posting`), într-o singură tranzacție cu rulajele. Perioadele închise blochează orice modificare.

**Valuta documentului.** Băncile și casa păstrează valuta pe document (`bank_statement.currency_code`, `cash_order.currency_code`); documentele de stoc sunt în valuta funcțională a firmei (`core.company.functional_currency`).

**Jurnalele** nu au tabele proprii: toate se citesc din `doc.document` + tabelele tipului (o singură interogare, `DocumentJournal.ListAsync`), deci un document există o singură dată și apare doar în jurnalul categoriei lui (D-060, D-064).

**Suma documentului (`total`)** este suma calculată de document (factura = valoarea cu TVA); doar documentele fără sumă proprie primesc la contabilizare suma înregistrărilor (D-065; corecția datelor existente — migrarea 0015).

---

## B. Propunerea inițială (Etapa 0, păstrată pentru istoric)

> Status: **PROPUNERE**. Pentru fiecare zonă este indicat corespondentul din 1C 7.7 **[IDENTIFICAT în 1Cv7.DD]**. Câmpurile noi sunt propuneri proprii.

## Convenții

- Chei primare `uuid` (v7, ordonabile în timp) — `id`.
- Toate tabelele de business au `company_id uuid not null` (FK `company`), indexat; RLS pe `company_id`.
- Bani: `numeric(18,2)`; cantități: `numeric(18,4)`; prețuri/cursuri: `numeric(18,6)`; cote %: `numeric(7,4)`. **Fără float.**
- Coloane comune pe obiecte: `created_at`, `created_by`, `updated_at`, `updated_by`, `row_version` (optimistic locking — analog `VERSTAMP`).
- Denumiri tabele în engleză, `snake_case`; sinonime RO în metadate.
- Schemă PostgreSQL: `core` (platformă), `acc` (contabilitate), `ref` (nomenclatoare), `doc` (documente), `audit`.

## 1. Platformă (`core`)

| Tabel | Rol | 1C 7.7 |
|---|---|---|
| `company` | Firme: denumire, formă juridică, IDNO/cod fiscal, cod TVA, status plătitor TVA, rezident, adrese, inspectorat fiscal, monedă funcțională | Constante 1869, 2665, 3790, 6260, 1871, 1998, 6449, 6163, 2660/10043 |
| `company_setting` | Setări periodice (`key`, `value jsonb`, `valid_from`) — conducător, contabil-șef, casier, cote CNAS/CNAM etc. | `1SCONST` (periodic, DATE) |
| `company_bank_account` | Conturi bancare (IBAN, bancă, valută, implicit) | ОсновнойБанк, КодБанка, РасчетныйСчет |
| `accounting_period` | `company_id, period (date, prima zi a lunii), status (open/closed), closed_at, closed_by` | „Запрет редактирования”, ACCDATE în `1SSYSTEM` |
| `app_user`, `role`, `permission`, `user_role`, `user_company` | Utilizatori și drepturi | `usrdef/users.usr` |
| `numerator` | Numerotare documente per companie/tip/prefix/an, unicitate | `1SDNLOCK`, DocNumDef |
| `md_object` | Registru metadate (tip, nume, sinonim RO/RU, versiune) | `1Cv7.MD` |
| `currency`, `currency_rate` | Valute, cursuri BNM pe dată | Справочник Валюты (SC205), procesarea CursBNM |

## 2. Nomenclatoare (`ref`)

Coloane comune: `id, company_id, code, name, parent_id (grupă), is_group, owner_id (dacă e subordonat), is_marked_deleted, full_name`.

| Tabel | 1C 7.7 | Atribute principale (din metadate) |
|---|---|---|
| `counterparty` | Контрагенты (SC488) | cod fiscal, cod TVA, IBAN/bancă, adresă, rezident, tip (client/furnizor/ambele) |
| `contract` | Договора (SC6898, subordonat partenerului) | număr, dată, valută, termen, tip |
| `item` | Номенклатура (SC656) | tip (marfă/serviciu/produs), UM, cotă TVA, preț, cod de bare, cont implicit |
| `material` | Материалы (SC1817) | — sau unificat în `item` cu `kind` (decizie D-007) |
| `low_value_item` | МБП (SC146) | |
| `fixed_asset` | ОсновныеСредства (SC846) | cont, cont amortizare, cont cheltuieli, valoare, % anual, valoare reziduală, date punere/scoatere în funcțiune, subdiviziune |
| `intangible_asset` | НематериальныеАктивы (SC3287) | |
| `employee` | Сотрудники (SC512) | IDNP, funcție, subdiviziune, salariu, scutiri, cont IBAN, persoane întreținute |
| `accountable_person` | Подотчетники (SC430) | gestionar / titular avans / loc de depozitare |
| `department` | Подразделения (SC792) | |
| `warehouse` | (în 1C: Подотчетники ca loc de depozitare) | **nou**: depozit explicit |
| `bank` | Банки / БанкиМолдовы | cod BIC |
| `vat_rate` | СтавкиНДС (SC6664) | cotă, cod |
| `tax`, `fund`, `cost_element`, `income_type`, `unit_of_measure`, `position`, `vehicle`, `fuel` | Налоги, Фонды, ЭлементыЗатрат, Доходы, ЕдиницыИзмерения, Должности, Автомобили, Топливо | |

## 3. Contabilitate (`acc`)

```sql
create table acc.chart (id uuid primary key, company_id uuid null, code text, name text);   -- plan de conturi (șablon global + copie per firmă)

create table acc.account (
  id uuid primary key,
  chart_id uuid not null references acc.chart,
  company_id uuid not null,
  code text not null,                 -- '211.1'
  parent_id uuid references acc.account,
  name_ro text not null, name_ru text,
  kind char(2) not null check (kind in ('A','P','AP')),
  is_currency bool not null default false,
  is_quantity bool not null default false,
  is_off_balance bool not null default false,   -- 8xx/9xx extrabilanțiere
  is_group bool not null default false,         -- conturile-grup nu primesc înregistrări
  is_active bool not null default true,
  unique (company_id, code)
);

create table acc.subconto_kind (id uuid primary key, code text unique, name_ro text, ref_table text);  -- Виды субконто

create table acc.account_subconto (
  account_id uuid references acc.account, position smallint check (position between 1 and 3),
  subconto_kind_id uuid references acc.subconto_kind,
  turnover_only bool default false,      -- OSCn: doar rulaje
  primary key (account_id, position)
);

create table acc.operation (            -- 1SOPER
  id uuid primary key, company_id uuid not null,
  document_id uuid not null unique references doc.document,
  op_date timestamptz not null, description text, total numeric(18,2) not null
);

create table acc.entry (                -- 1SENTRY
  id uuid primary key, company_id uuid not null,
  operation_id uuid not null references acc.operation on delete restrict,
  line_no int not null,
  entry_date date not null, period date not null,
  debit_account_id uuid not null references acc.account,
  credit_account_id uuid not null references acc.account,
  amount numeric(18,2) not null check (amount <> 0 or quantity <> 0),
  currency_id uuid, currency_amount numeric(18,2),
  quantity numeric(18,4) default 0,
  dt_sc1 uuid, dt_sc2 uuid, dt_sc3 uuid,    -- valorile subconto (referințe polimorfe; tipul vine din account_subconto)
  ct_sc1 uuid, ct_sc2 uuid, ct_sc3 uuid,
  content text,                             -- SP210 СодержаниеПроводки
  journal_no text,                          -- SP297 НомерЖурнала
  doc_line_no int                           -- DOCLINENO
);

create table acc.balance (              -- 1SBKTTL: solduri/rulaje pe lună
  company_id uuid, period date, account_id uuid, currency_id uuid,
  sc1 uuid, sc2 uuid, sc3 uuid,
  opening_dt numeric(18,2), opening_ct numeric(18,2),
  turnover_dt numeric(18,2), turnover_ct numeric(18,2),
  opening_qty numeric(18,4), turnover_qty_dt numeric(18,4), turnover_qty_ct numeric(18,4),
  opening_cur numeric(18,2), turnover_cur_dt numeric(18,2), turnover_cur_ct numeric(18,2)
  -- PK pe (company_id, period, account_id, coalesce(...)) prin index unic cu expresii
);

create table acc.correct_correspondence (debit_mask text, credit_mask text, company_id uuid);  -- 1SCORENT (opțional)
create table acc.typical_operation (id uuid primary key, company_id uuid, name text, template jsonb);  -- 1STOPER
```

**Format notă:** în entry, partea dublă este reprezentată ca în 1C (o linie = un debit + un credit). Echilibrul Dt=Ct este deci garantat structural; validările suplimentare: conturi nu sunt grupă, active, perioadă deschisă, subconto obligatorii completate și de tipul corect, valută doar pe conturi valutare, cantitate doar pe conturi cantitative.

**Trigger-e de protecție:** `acc.entry` și `acc.operation` — INSERT/DELETE doar prin funcția de postare (rol `posting_engine`), refuz dacă `accounting_period.status = 'closed'`.

## 4. Documente (`doc`)

```sql
create table doc.document (             -- 1SJOURN
  id uuid primary key, company_id uuid not null,
  doc_type text not null,              -- 'GoodsReceipt', 'Invoice', ...
  number text not null, prefix text,
  doc_date date not null, doc_time time not null, seq bigint not null,
  status text not null check (status in ('draft','posted','marked_deleted','cancelled')),
  posted_at timestamptz, posted_by uuid,
  author_id uuid, comment text, guid_ext text,  -- SP3862 Автор, SP7296 Коммент, SP9860 GUID (e-Factura)
  counterparty_id uuid, contract_id uuid, total numeric(18,2), currency_id uuid,  -- coloane comune pentru jurnale (DocSelRefObj)
  base_document_id uuid references doc.document,   -- document de bază (1SCRDOC)
  reverses_document_id uuid references doc.document, -- storno/corecție
  row_version int not null default 1,
  unique (company_id, doc_type, prefix, number, extract(year from doc_date))
);
create table doc.document_version (document_id uuid, version int, snapshot jsonb, changed_at timestamptz, changed_by uuid, reason text);
```

Per tip de document: `doc.<tip>` (antet, `document_id` PK/FK) + `doc.<tip>_line` (`document_id`, `line_no`, ...). Primele tipuri: `goods_receipt` (ПоступлениеТМЦ), `sales_invoice` (ТовароТрансНакл), `bank_statement` (ОбработкаБанка), `cash_in`/`cash_out` (ПриходныйОрдер/РасходныйОрдер), `manual_operation` (Операция), `transfer` (НаклНаПеремещение), `inventory_count` (ИнвентаризационнаяОпись), `payroll_accrual`/`payroll_payment`, `depreciation`, `vat_sales_book`/`vat_purchase_book`.

## 5. Gestiune (registre operative — nou față de configurația existentă)

```sql
create table doc.stock_movement (       -- registru de stocuri (analog РегистрОстатки din alte configurații 1C)
  company_id uuid, document_id uuid, line_no int, movement_date timestamptz,
  warehouse_id uuid, item_id uuid, batch_id uuid null,
  direction smallint check (direction in (1,-1)),
  quantity numeric(18,4), cost_amount numeric(18,2)
);
create table doc.stock_balance (company_id uuid, period date, warehouse_id uuid, item_id uuid, batch_id uuid, quantity numeric(18,4), cost_amount numeric(18,2));
```
Metoda de evaluare a costului (CMP / FIFO) — decizie în așteptare (Q-05).

## 6. Audit (`audit`)

```sql
create table audit.log (
  id bigserial primary key, at timestamptz default now(), user_id uuid, company_id uuid,
  action text,           -- create/update/post/unpost/mark_delete/close_period/login...
  object_type text, object_id uuid, old_value jsonb, new_value jsonb, client_info text
);  -- fără UPDATE/DELETE (revoke + trigger)
```

## 6a. Import PDF (`imp`, migrarea 0020)

| Tabel | Conținut |
|---|---|
| `imp.pdf_import` | un PDF încărcat: fișierul original (`file_data` bytea, `file_sha256` unic pe firmă, `file_size`, `page_count`), `status` (loaded / recognized / needs_review / verified / error / created / posted), `doc_kind` (bank_statement, payment_order, purchase_invoice, sales_invoice, proforma, foreign, unknown), `text_source` (text / ocr / mixed), câmpurile principale (număr, dată, partener, cod fiscal, sumă, TVA, valută), `recognition` jsonb (câmpuri cu valoare, încredere, pagină, zonă; rânduri; tranzacții), `checks` jsonb (verificările), cine/când a încărcat și modificat, `row_version` |
| `imp.pdf_import_document` | legătura import → documente contabile (`doc.document`, unic); un extras bancar produce câte un document pe zi |

Documentele create au `doc.document.external_ref = 'PDF:<id import>'` (extrasele: `'PDF:<id>:<aaaa-ll-zz>'`). Istoricul: `audit.log` cu `object_type = 'pdf_import'`.

## 7. Diagrama relațiilor (simplificată)

```
company ─┬─< accounting_period
         ├─< account >─< account_subconto >── subconto_kind
         ├─< counterparty ─< contract
         ├─< document ─┬─ <type header> ─< <type>_line
         │             ├─ operation ─< entry >── account (Dt, Ct)
         │             └─< stock_movement
         └─< balance (period × account × subconto)
```
