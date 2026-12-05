-- 0005_catalogs.sql — Etapa 3: atributele nomenclatoarelor de bază.
-- Fiecare rând are același id cu obiectul analitic din ref.analytic (D-017): codul și denumirea stau acolo,
-- atributele specifice aici. Corespondențe 1C: Контрагенты SC488, Договора SC6898, Банки SC1564,
-- Сотрудники SC512, Номенклатура SC656, Материалы SC1817, СтавкиНДС SC6664, ЕдиницыИзмерения SC8470.

insert into acc.subconto_kind (code, name_ro, name_1c, sort) values
    ('unit', 'Unități de măsură', 'ЕдиницыИзмерения', 260);

create table ref.counterparty (
    id               uuid primary key references ref.analytic(id) on delete cascade,
    full_name        text,
    fiscal_code      text check (fiscal_code ~ '^[0-9]{1,13}$'),     -- IDNO / IDNP
    vat_code         text check (vat_code ~ '^[0-9]{1,13}$'),
    is_resident      boolean not null default true,
    legal_address    text,
    postal_address   text,
    phone            text,
    email            text,
    iban             text check (iban ~ '^[A-Z0-9]{5,34}$'),
    bank_name        text,
    bank_code        text,
    director         text,
    contact_person   text
);
create index ix_counterparty_fiscal on ref.counterparty (fiscal_code);

create table ref.contract (
    id               uuid primary key references ref.analytic(id) on delete cascade,
    counterparty_id  uuid references ref.analytic(id),
    contract_date    date,
    valid_until      date,
    currency_code    char(3) references core.currency(code),
    note             text
);

create table ref.bank_account (
    id             uuid primary key references ref.analytic(id) on delete cascade,
    iban           text check (iban ~ '^[A-Z0-9]{5,34}$'),
    bic            text,
    bank_name      text,
    currency_code  char(3) references core.currency(code)
);

create table ref.employee (
    id              uuid primary key references ref.analytic(id) on delete cascade,
    idnp            text check (idnp ~ '^[0-9]{13}$'),
    position        text,
    hire_date       date,
    dismissal_date  date,
    base_salary     numeric(18,2) check (base_salary >= 0),
    iban            text check (iban ~ '^[A-Z0-9]{5,34}$'),
    check (dismissal_date is null or hire_date is null or dismissal_date >= hire_date)
);

-- mărfuri, servicii, produse (subconto „item”) și materiale (subconto „material”)
create table ref.item (
    id         uuid primary key references ref.analytic(id) on delete cascade,
    item_kind  text not null default 'goods' check (item_kind in ('goods', 'service', 'product', 'material')),
    unit       text,
    vat_rate   numeric(7,4) check (vat_rate >= 0 and vat_rate <= 100),
    price      numeric(18,6) check (price >= 0),
    barcode    text
);

create table ref.vat_rate (
    id    uuid primary key references ref.analytic(id) on delete cascade,
    rate  numeric(7,4) not null check (rate >= 0 and rate <= 100)
);
