-- 0008_stock.sql — Etapa 5: stocuri și vânzări.
-- Ca în configurația 1C: stocul se ține pe conturile cantitative (211.x, 216.x, 217.x) cu subconto
-- articol + gestionar (Подотчетники); soldul cantitativ și valoric se citește din rulajele contabile.
-- Corespondențe: ПоступлениеТМЦ → goods_receipt, ТовароТрансНакл → sales_invoice, НаклНаПеремещение → stock_transfer,
-- СписаниеТМЦ → stock_writeoff, ИнвентаризационнаяОпись → inventory_count.

create table doc.stock_doc (
    document_id            uuid primary key references doc.document(id) on delete cascade,
    counterparty_id        uuid references ref.analytic(id),
    contract_id            uuid references ref.analytic(id),
    warehouse_id           uuid references ref.analytic(id),          -- gestionar / loc de depozitare
    warehouse_to_id        uuid references ref.analytic(id),          -- transfer: destinația
    settlement_account_id  uuid references acc.account(id),           -- 521.1 (furnizor) / 221.1 (client)
    vat_account_id         uuid references acc.account(id),           -- 534.4
    corr_account_id        uuid references acc.account(id),           -- casare: cheltuieli; inventariere: venituri din plusuri
    shortage_account_id    uuid references acc.account(id),           -- inventariere: cheltuieli din lipsuri
    partner_doc_no         text,                                      -- nr. facturii furnizorului
    partner_doc_date       date,
    prices_include_vat     boolean not null default false
);

create table doc.stock_doc_line (
    document_id         uuid not null references doc.document(id) on delete cascade,
    line_no             integer not null check (line_no > 0),
    item_id             uuid references ref.analytic(id),
    account_id          uuid references acc.account(id),              -- contul de stoc (sau de cheltuieli la recepția de servicii)
    revenue_account_id  uuid references acc.account(id),              -- factură: 611.x
    cost_account_id     uuid references acc.account(id),              -- factură: 711.x
    quantity            numeric(18,4) not null default 0,
    quantity_book       numeric(18,4) not null default 0,             -- inventariere: cantitatea scriptică
    price               numeric(18,6) not null default 0,
    amount              numeric(18,2) not null default 0,             -- fără TVA
    vat_rate            numeric(7,4) not null default 0 check (vat_rate >= 0 and vat_rate <= 100),
    vat_amount          numeric(18,2) not null default 0,
    primary key (document_id, line_no)
);

create trigger trg_stock_doc_guard before insert or update or delete on doc.stock_doc
    for each row execute function doc.guard_lines();
create trigger trg_stock_doc_line_guard before insert or update or delete on doc.stock_doc_line
    for each row execute function doc.guard_lines();

-- „Granița secvenței” (1C: граница последовательности): un document de stoc contabilizat în trecut poate schimba
-- costul ieșirilor ulterioare; data de la care trebuie recontabilizate documentele se reține aici.
create table doc.stock_sequence (
    company_id   uuid primary key references core.company(id),
    broken_from  date not null
);
