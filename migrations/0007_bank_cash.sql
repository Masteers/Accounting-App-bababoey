-- 0007_bank_cash.sql — Etapa 4: Banca și Casa.
-- Corespondențe 1C 7.7: ОбработкаБанка / ОбработкаБанкаВал (DH3389 / DH4690) → bank_statement,
-- ПриходныйОрдер / РасходныйОрдер (DH579 / …) → cash_order, ПлатежноеПоручение / Ordin_de_Plata → payment_order.

-- Extras bancar: antet + rânduri de încasare (+1) / plată (−1)
create table doc.bank_statement (
    document_id      uuid primary key references doc.document(id) on delete cascade,
    bank_account_id  uuid not null references acc.account(id),          -- contul contabil (242.1, 243.1 …)
    bank_item_id     uuid references ref.analytic(id),                   -- contul bancar al firmei (subconto „bank_account”)
    currency_code    char(3) references core.currency(code),            -- doar pentru conturi valutare
    rate             numeric(18,6) check (rate > 0)
);

create table doc.bank_statement_line (
    document_id      uuid not null references doc.document(id) on delete cascade,
    line_no          integer not null check (line_no > 0),
    direction        smallint not null check (direction in (1, -1)),
    corr_account_id  uuid references acc.account(id),
    sc1 uuid references ref.analytic(id), sc2 uuid references ref.analytic(id), sc3 uuid references ref.analytic(id),
    amount           numeric(18,2) not null default 0,                   -- în lei
    currency_amount  numeric(18,2) not null default 0,                   -- în valuta extrasului
    payment_no       text,
    content          text,
    primary key (document_id, line_no)
);

-- Dispoziție de încasare (cash_receipt) / de plată (cash_payment)
create table doc.cash_order (
    document_id      uuid primary key references doc.document(id) on delete cascade,
    cash_account_id  uuid not null references acc.account(id),          -- 241.1 / 241.2
    corr_account_id  uuid references acc.account(id),
    sc1 uuid references ref.analytic(id), sc2 uuid references ref.analytic(id), sc3 uuid references ref.analytic(id),
    amount           numeric(18,2) not null default 0,
    currency_code    char(3) references core.currency(code),
    currency_amount  numeric(18,2) not null default 0,
    rate             numeric(18,6) check (rate > 0),
    person           text,       -- ПринятоОт / Выдать: de la cine / cui
    basis            text,       -- Основание: temeiul
    attachment       text,       -- Приложение: anexă
    vat_amount       numeric(18,2) not null default 0 check (vat_amount >= 0)
);

-- Ordin de plată (document de tipărit, nu generează înregistrări)
create table doc.payment_order (
    document_id             uuid primary key references doc.document(id) on delete cascade,
    payer_bank_item_id      uuid references ref.analytic(id),
    beneficiary_id          uuid references ref.analytic(id),
    beneficiary_name        text,
    beneficiary_fiscal_code text,
    beneficiary_iban        text,
    beneficiary_bank        text,
    beneficiary_bank_code   text,
    amount                  numeric(18,2) not null check (amount > 0),
    vat_amount              numeric(18,2) not null default 0 check (vat_amount >= 0),
    purpose                 text not null check (length(trim(purpose)) > 0),
    urgent                  boolean not null default false
);

-- documentele contabilizate nu-și schimbă nici antetul specific, nici rândurile
create trigger trg_bank_statement_guard before insert or update or delete on doc.bank_statement
    for each row execute function doc.guard_lines();
create trigger trg_bank_statement_line_guard before insert or update or delete on doc.bank_statement_line
    for each row execute function doc.guard_lines();
create trigger trg_cash_order_guard before insert or update or delete on doc.cash_order
    for each row execute function doc.guard_lines();
