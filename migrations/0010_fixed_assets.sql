-- 0010_fixed_assets.sql — Etapa 7: mijloace fixe.
-- Atributele urmează nomenclatorul 1C ОсновныеСредства (SC846): rata anuală (ГодовойПроцИзн), data punerii în funcțiune (ДатаВвода),
-- contul de uzură (СчетИзноса), contul de cheltuieli (СчетЗатрат), valoarea reziduală, data ieșirii, „nu se amortizează”.
-- Valoarea de intrare și amortizarea cumulată NU se stochează aici: se citesc din conturile 123.x / 124.x (soldul contabil).

create table ref.fixed_asset (
    id                       uuid primary key references ref.analytic(id) on delete cascade,
    inventory_no             text,
    department_id            uuid references ref.analytic(id),
    commissioning_date       date,
    method                   text not null default 'rate' check (method in ('rate', 'life')),   -- rată anuală % / durată de utilizare
    annual_rate              numeric(7,4) check (annual_rate >= 0 and annual_rate <= 100),
    useful_life_months       numeric(5,0) check (useful_life_months > 0),
    residual_value           numeric(18,2) not null default 0 check (residual_value >= 0),
    start_rule               text not null default 'next_month' check (start_rule in ('next_month', 'same_month')),
    depreciation_account_id  uuid references acc.account(id),
    expense_account_id       uuid references acc.account(id),
    disposal_date            date,
    no_depreciation          boolean not null default false
);

-- Rânduri ale documentelor de mijloace fixe: punere în funcțiune, amortizare, ieșire
create table doc.asset_line (
    document_id              uuid not null references doc.document(id) on delete cascade,
    line_no                  integer not null check (line_no > 0),
    asset_id                 uuid not null references ref.analytic(id),
    asset_account_id         uuid references acc.account(id),          -- 123.x
    depreciation_account_id  uuid references acc.account(id),          -- 124.x
    expense_account_id       uuid references acc.account(id),          -- 713.2 / 712.2 / 721.2 …
    source_account_id        uuid references acc.account(id),          -- punere în funcțiune: 121.3 / 521.1 …
    source_sc1               uuid references ref.analytic(id),
    amount                   numeric(18,2) not null default 0,
    primary key (document_id, line_no)
);
create index ix_asset_line_asset on doc.asset_line (asset_id);

create trigger trg_asset_line_guard before insert or update or delete on doc.asset_line
    for each row execute function doc.guard_lines();
