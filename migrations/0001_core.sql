-- 0001_core.sql — Etapa 1: schema platformei (core) și auditul (audit)
-- Convenții: vezi docs/DATABASE_SCHEMA.md. Bani numeric(18,2), cursuri numeric(18,6). Fără float.
-- Migrările sunt aplicate de CE.Infrastructure.Db.MigrationRunner, fiecare într-o tranzacție proprie.

create schema if not exists core;
create schema if not exists audit;

-- ---------------------------------------------------------------- valute
create table core.currency (
    code          char(3)  primary key check (code ~ '^[A-Z]{3}$'),   -- ISO 4217
    numeric_code  char(3)  not null unique check (numeric_code ~ '^[0-9]{3}$'),
    name_ro       text     not null,
    name_ru       text
);

insert into core.currency (code, numeric_code, name_ro, name_ru) values
    ('MDL', '498', 'Leu moldovenesc', 'Молдавский лей'),
    ('EUR', '978', 'Euro',            'Евро'),
    ('USD', '840', 'Dolar american',  'Доллар США'),
    ('RON', '946', 'Leu românesc',    'Румынский лей'),
    ('RUB', '643', 'Rublă rusească',  'Российский рубль'),
    ('UAH', '980', 'Grivnă ucraineană','Украинская гривна');

create table core.currency_rate (
    currency_code char(3)       not null references core.currency(code),
    rate_date     date          not null,
    rate          numeric(18,6) not null check (rate > 0),   -- MDL pentru `multiplier` unități de valută
    multiplier    integer       not null default 1 check (multiplier > 0),
    source        text          not null default 'manual',  -- 'BNM' / 'manual'
    primary key (currency_code, rate_date)
);

-- ---------------------------------------------------------------- utilizatori și roluri
create table core.app_user (
    id            uuid        primary key,
    login         text        not null check (login ~ '^[A-Za-z0-9._-]{2,64}$'),
    full_name     text        not null check (length(trim(full_name)) > 0),
    password_hash text        not null,
    is_active     boolean     not null default true,
    created_at    timestamptz not null default now(),
    updated_at    timestamptz,
    row_version   integer     not null default 1
);
create unique index ux_app_user_login on core.app_user (lower(login));

create table core.role (
    code    text primary key,
    name_ro text not null
);
insert into core.role (code, name_ro) values
    ('admin',       'Administrator'),
    ('chief',       'Contabil-șef'),
    ('accountant',  'Contabil'),
    ('operator',    'Operator'),
    ('viewer',      'Doar vizualizare');

create table core.user_role (
    user_id   uuid not null references core.app_user(id) on delete cascade,
    role_code text not null references core.role(code),
    primary key (user_id, role_code)
);

-- ---------------------------------------------------------------- companii
create table core.company (
    id                   uuid        primary key,
    name                 text        not null check (length(trim(name)) > 0),   -- denumirea scurtă (1C: НазваниеОрганизации)
    full_name            text,                                                   -- denumirea completă
    legal_form           text,                                                   -- SRL, SA, II, GȚ, ÎI, birou notarial...
    fiscal_code          text        check (fiscal_code ~ '^[0-9]{1,13}$'),     -- IDNO / cod fiscal (1C const. 2665 / 6260)
    vat_code             text        check (vat_code ~ '^[0-9]{1,13}$'),        -- cod TVA (1C const. 3790)
    is_vat_payer         boolean     not null default false,                    -- 1C const. 6449
    legal_address        text,
    postal_address       text,
    phone                text,
    email                text,
    tax_inspectorate     text,
    functional_currency  char(3)     not null default 'MDL' references core.currency(code),
    is_marked_deleted    boolean     not null default false,
    created_at           timestamptz not null default now(),
    created_by           uuid        references core.app_user(id),
    updated_at           timestamptz,
    updated_by           uuid        references core.app_user(id),
    row_version          integer     not null default 1
);
-- același cod fiscal nu poate aparține la două firme active (duplicatele din 1C nu se mai repetă)
create unique index ux_company_fiscal_code on core.company (fiscal_code)
    where fiscal_code is not null and not is_marked_deleted;

create table core.user_company (
    user_id    uuid not null references core.app_user(id) on delete cascade,
    company_id uuid not null references core.company(id) on delete cascade,
    primary key (user_id, company_id)
);

-- setări periodice ale firmei (analog constantelor periodice din 1SCONST): valoarea valabilă la data D
-- este rândul cu cel mai mare valid_from <= D
create table core.company_setting (
    company_id  uuid        not null references core.company(id),
    key         text        not null check (key ~ '^[a-z][a-z0-9_.]*$'),
    valid_from  date        not null,
    value       jsonb       not null,
    changed_at  timestamptz not null default now(),
    changed_by  uuid        references core.app_user(id),
    primary key (company_id, key, valid_from)
);

-- ---------------------------------------------------------------- perioade contabile
create table core.accounting_period (
    company_id  uuid        not null references core.company(id),
    period      date        not null check (extract(day from period) = 1),   -- prima zi a lunii
    status      text        not null check (status in ('open', 'closed')),
    changed_at  timestamptz not null default now(),
    changed_by  uuid        references core.app_user(id),
    primary key (company_id, period)
);

-- Închiderea este monotonă (D-015): toate lunile <= granița sunt închise, cele de după sunt deschise.
-- Rândurile păstrează istoricul operațiunilor; o lună e închisă dacă există un rând închis la ea sau după ea.
create function core.is_period_closed(p_company uuid, p_date date) returns boolean
    language sql stable as
$$
    select exists (select 1
                     from core.accounting_period
                    where company_id = p_company
                      and status = 'closed'
                      and period >= date_trunc('month', p_date)::date);
$$;

create function core.closed_through(p_company uuid) returns date
    language sql stable as
$$
    select max(period) from core.accounting_period where company_id = p_company and status = 'closed';
$$;

-- ---------------------------------------------------------------- numerotare documente
create table core.numerator (
    company_id  uuid    not null references core.company(id),
    doc_type    text    not null,
    prefix      text    not null default '',
    year        integer not null check (year between 1900 and 2999),
    last_value  bigint  not null check (last_value >= 0),
    primary key (company_id, doc_type, prefix, year)
);

-- întoarce următorul număr; atomic (blocare pe rând), fără goluri în interiorul tranzacției care reușește
create function core.next_number(p_company uuid, p_doc_type text, p_prefix text, p_year integer) returns bigint
    language sql volatile as
$$
    insert into core.numerator (company_id, doc_type, prefix, year, last_value)
    values (p_company, p_doc_type, coalesce(p_prefix, ''), p_year, 1)
    on conflict (company_id, doc_type, prefix, year)
    do update set last_value = core.numerator.last_value + 1
    returning last_value;
$$;

-- ---------------------------------------------------------------- audit (append-only)
create table audit.log (
    id           bigserial   primary key,
    at           timestamptz not null default clock_timestamp(),
    user_id      uuid,
    company_id   uuid,
    action       text        not null,      -- create / update / mark_delete / close_period / reopen_period / login ...
    object_type  text        not null,
    object_id    text,
    old_value    jsonb,
    new_value    jsonb,
    client_info  text
);
create index ix_audit_log_object on audit.log (object_type, object_id);
create index ix_audit_log_company_at on audit.log (company_id, at);

create function audit.forbid_change() returns trigger
    language plpgsql as
$$
begin
    raise exception 'audit.log este append-only: % interzis', tg_op
        using errcode = 'insufficient_privilege';
end;
$$;

create trigger trg_audit_log_no_update before update or delete on audit.log
    for each row execute function audit.forbid_change();
create trigger trg_audit_log_no_truncate before truncate on audit.log
    for each statement execute function audit.forbid_change();
