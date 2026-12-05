-- 0002_accounting.sql — Etapa 2: plan de conturi, analitică (subconto), documente, înregistrări contabile, rulaje.
-- Corespondențe 1C 7.7: acc.account ← 1SACCS, acc.entry ← 1SENTRY, acc.turnover ← 1SBKTTL, doc.document ← 1SJOURN.
-- Bani numeric(18,2), cantități numeric(18,4). Fără float.

create schema if not exists acc;
create schema if not exists ref;
create schema if not exists doc;

-- ---------------------------------------------------------------- tipuri de subconto (Виды субконто)
create table acc.subconto_kind (
    code      text primary key check (code ~ '^[a-z][a-z0-9_]*$'),
    name_ro   text not null,
    name_1c   text not null,        -- denumirea din configurația 1C 7.7 (identificată)
    sort      integer not null
);

insert into acc.subconto_kind (code, name_ro, name_1c, sort) values
    ('counterparty',     'Parteneri',                                   'Контрагенты',              10),
    ('contract',         'Contracte',                                   'Договора',                 20),
    ('item',             'Mărfuri și servicii (nomenclator)',           'Номенклатура',             30),
    ('material',         'Materiale',                                   'Материалы',                40),
    ('low_value_item',   'Obiecte de mică valoare',                     'МБП',                      50),
    ('fixed_asset',      'Mijloace fixe',                               'ОсновныеСредства',         60),
    ('intangible',       'Imobilizări necorporale',                     'НематериальныеАктивы',     70),
    ('land',             'Terenuri',                                    'ЗемельныеУчастки',         80),
    ('employee',         'Angajați',                                    'Сотрудники',               90),
    ('accountable',      'Gestionari / titulari de avans',              'Подотчетники',            100),
    ('department',       'Subdiviziuni',                                'Подразделения',           110),
    ('bank_account',     'Conturi bancare',                             'Банки',                   120),
    ('cost_element',     'Elemente de cheltuieli',                      'ЭлементыЗатрат',          130),
    ('income',           'Tipuri de venituri',                          'Доходы',                  140),
    ('tax',              'Impozite și taxe',                            'Налоги',                  150),
    ('fund',             'Fonduri',                                     'Фонды',                   160),
    ('shareholder',      'Asociați / acționari',                        'Акционеры',               170),
    ('investment_type',  'Tipuri de investiții',                        'ВидыИнвестиций',          180),
    ('formation_year',   'Anul formării',                               'ГодФормирования',         190),
    ('vat_rate',         'Cote TVA',                                    'СтавкиНДС',               200),
    ('vehicle',          'Automobile',                                  'Автомобили',              210),
    ('tires_batteries',  'Anvelope și acumulatori',                     'ШиныИАкумуляторы',        220),
    ('deferred_expense', 'Cheltuieli anticipate',                       'ТекущРасхБудущихПериодов', 230),
    ('strict_form',      'Formulare tipizate cu regim special',         'БланкиСтрОтч',            240),
    ('universal',        'Universal',                                   'Универсальное',           250);

-- ---------------------------------------------------------------- șablonul planului de conturi (global, read-only)
create table acc.chart_template (
    code            text primary key,
    parent_code     text references acc.chart_template(code),
    name_ro         text not null,
    name_ru         text,
    kind            text not null check (kind in ('A', 'P', 'AP')),
    is_currency     boolean not null,
    is_quantity     boolean not null,
    is_off_balance  boolean not null,   -- 1C SCHSINGLE: înregistrare cu o singură parte
    is_group        boolean not null,
    level           smallint not null,
    sc1 text references acc.subconto_kind(code),
    sc2 text references acc.subconto_kind(code),
    sc3 text references acc.subconto_kind(code),
    sort_key        text not null
);

-- ---------------------------------------------------------------- planul de conturi al firmei
create table acc.account (
    id              uuid primary key,
    company_id      uuid not null references core.company(id),
    code            text not null check (code ~ '^[0-9A-Za-zА-Яа-я]+(\.[0-9A-Za-zА-Яа-я]+)*$'),
    parent_id       uuid references acc.account(id),
    name_ro         text not null check (length(trim(name_ro)) > 0),
    name_ru         text,
    kind            text not null check (kind in ('A', 'P', 'AP')),
    is_currency     boolean not null default false,
    is_quantity     boolean not null default false,
    is_off_balance  boolean not null default false,
    is_group        boolean not null default false,   -- conturile-grup nu primesc înregistrări
    is_active       boolean not null default true,
    sort_key        text not null,
    created_at      timestamptz not null default now(),
    updated_at      timestamptz,
    row_version     integer not null default 1,
    unique (company_id, code)
);
create index ix_account_parent on acc.account (parent_id);

create table acc.account_subconto (
    account_id  uuid not null references acc.account(id) on delete cascade,
    position    smallint not null check (position between 1 and 3),
    kind_code   text not null references acc.subconto_kind(code),
    primary key (account_id, position)
);

-- ---------------------------------------------------------------- obiecte analitice (valorile subconto)
-- Registru de identitate pentru toate obiectele folosite ca subconto. Nomenclatoarele specializate din
-- Etapa 3 (parteneri, angajați...) vor avea același id (1:1) cu un rând de aici, deci înregistrările
-- contabile au întotdeauna o cheie externă validă.
create table ref.analytic (
    id                 uuid primary key,
    company_id         uuid not null references core.company(id),
    kind_code          text not null references acc.subconto_kind(code),
    code               text not null check (length(trim(code)) > 0),
    name               text not null check (length(trim(name)) > 0),
    is_marked_deleted  boolean not null default false,
    created_at         timestamptz not null default now(),
    row_version        integer not null default 1,
    unique (company_id, kind_code, code)
);
create index ix_analytic_kind on ref.analytic (company_id, kind_code, lower(name));

-- ---------------------------------------------------------------- documente (antet comun, 1SJOURN)
create table doc.document (
    id                    uuid primary key,
    company_id            uuid not null references core.company(id),
    doc_type              text not null,
    number                text not null,
    doc_date              date not null,
    doc_year              integer generated always as (extract(year from doc_date)::integer) stored,
    status                text not null default 'draft' check (status in ('draft', 'posted')),
    is_marked_deleted     boolean not null default false,
    comment               text,
    total                 numeric(18,2) not null default 0,
    reverses_document_id  uuid references doc.document(id),
    posted_at             timestamptz,
    posted_by             uuid references core.app_user(id),
    created_at            timestamptz not null default now(),
    created_by            uuid references core.app_user(id),
    updated_at            timestamptz,
    updated_by            uuid references core.app_user(id),
    row_version           integer not null default 1,
    check (not (is_marked_deleted and status = 'posted')),
    unique (company_id, doc_type, doc_year, number)
);
create index ix_document_company_date on doc.document (company_id, doc_date, created_at);

-- Operație manuală (Операция): rândurile sunt înregistrările introduse de utilizator
create table doc.manual_operation_line (
    document_id        uuid not null references doc.document(id) on delete cascade,
    line_no            integer not null check (line_no > 0),
    debit_account_id   uuid references acc.account(id),
    credit_account_id  uuid references acc.account(id),
    dt_sc1 uuid references ref.analytic(id), dt_sc2 uuid references ref.analytic(id), dt_sc3 uuid references ref.analytic(id),
    ct_sc1 uuid references ref.analytic(id), ct_sc2 uuid references ref.analytic(id), ct_sc3 uuid references ref.analytic(id),
    amount             numeric(18,2) not null default 0,
    currency_code      char(3) references core.currency(code),
    currency_amount    numeric(18,2) not null default 0,
    quantity           numeric(18,4) not null default 0,
    content            text,
    primary key (document_id, line_no)
);

-- ---------------------------------------------------------------- înregistrări contabile (1SENTRY)
create table acc.entry (
    id                 bigserial primary key,
    company_id         uuid not null references core.company(id),
    document_id        uuid not null references doc.document(id),
    line_no            integer not null,
    entry_date         date not null,
    period             date generated always as (date_trunc('month', entry_date::timestamp)::date) stored,
    debit_account_id   uuid references acc.account(id),
    credit_account_id  uuid references acc.account(id),
    dt_sc1 uuid references ref.analytic(id), dt_sc2 uuid references ref.analytic(id), dt_sc3 uuid references ref.analytic(id),
    ct_sc1 uuid references ref.analytic(id), ct_sc2 uuid references ref.analytic(id), ct_sc3 uuid references ref.analytic(id),
    amount             numeric(18,2) not null,
    currency_code      char(3) references core.currency(code),
    currency_amount    numeric(18,2) not null default 0,
    quantity           numeric(18,4) not null default 0,
    content            text,
    check (debit_account_id is not null or credit_account_id is not null),
    check (amount <> 0 or quantity <> 0 or currency_amount <> 0),
    unique (document_id, line_no)
);
create index ix_entry_company_date on acc.entry (company_id, entry_date);
create index ix_entry_debit on acc.entry (debit_account_id, entry_date);
create index ix_entry_credit on acc.entry (credit_account_id, entry_date);

-- ---------------------------------------------------------------- rulaje lunare (1SBKTTL)
-- Soldul la începutul lunii P = suma rulajelor lunilor < P (nu se stochează solduri → contabilizarea
-- unui document „în trecut” nu cere recalcularea lunilor ulterioare).
create table acc.turnover (
    company_id     uuid not null references core.company(id),
    period         date not null,
    account_id     uuid not null references acc.account(id),
    sc1            uuid not null default '00000000-0000-0000-0000-000000000000',
    sc2            uuid not null default '00000000-0000-0000-0000-000000000000',
    sc3            uuid not null default '00000000-0000-0000-0000-000000000000',
    currency_code  text not null default '',
    dt             numeric(18,2) not null default 0,
    ct             numeric(18,2) not null default 0,
    qty_dt         numeric(18,4) not null default 0,
    qty_ct         numeric(18,4) not null default 0,
    cur_dt         numeric(18,2) not null default 0,
    cur_ct         numeric(18,2) not null default 0,
    primary key (company_id, account_id, period, sc1, sc2, sc3, currency_code)
);
create index ix_turnover_company_period on acc.turnover (company_id, period);

-- Adaugă (p_sign = 1) sau scade (p_sign = -1) înregistrările unui document în rulaje.
create function acc.apply_document_turnover(p_doc uuid, p_sign integer) returns void
    language sql as
$$
    insert into acc.turnover as t (company_id, period, account_id, sc1, sc2, sc3, currency_code,
                                   dt, ct, qty_dt, qty_ct, cur_dt, cur_ct)
    select company_id, period, account_id, sc1, sc2, sc3, cur,
           sum(dt) * p_sign, sum(ct) * p_sign, sum(qty_dt) * p_sign, sum(qty_ct) * p_sign, sum(cur_dt) * p_sign, sum(cur_ct) * p_sign
      from (select e.company_id, e.period, e.debit_account_id as account_id,
                   coalesce(e.dt_sc1, '00000000-0000-0000-0000-000000000000') as sc1,
                   coalesce(e.dt_sc2, '00000000-0000-0000-0000-000000000000') as sc2,
                   coalesce(e.dt_sc3, '00000000-0000-0000-0000-000000000000') as sc3,
                   case when a.is_currency then coalesce(e.currency_code, '') else '' end as cur,
                   e.amount as dt, 0::numeric as ct,
                   case when a.is_quantity then e.quantity else 0 end as qty_dt, 0::numeric as qty_ct,
                   case when a.is_currency then e.currency_amount else 0 end as cur_dt, 0::numeric as cur_ct
              from acc.entry e join acc.account a on a.id = e.debit_account_id
             where e.document_id = p_doc
            union all
            select e.company_id, e.period, e.credit_account_id,
                   coalesce(e.ct_sc1, '00000000-0000-0000-0000-000000000000'),
                   coalesce(e.ct_sc2, '00000000-0000-0000-0000-000000000000'),
                   coalesce(e.ct_sc3, '00000000-0000-0000-0000-000000000000'),
                   case when a.is_currency then coalesce(e.currency_code, '') else '' end,
                   0, e.amount,
                   0, case when a.is_quantity then e.quantity else 0 end,
                   0, case when a.is_currency then e.currency_amount else 0 end
              from acc.entry e join acc.account a on a.id = e.credit_account_id
             where e.document_id = p_doc) x
     group by company_id, period, account_id, sc1, sc2, sc3, cur
    on conflict (company_id, account_id, period, sc1, sc2, sc3, currency_code) do update
       set dt = t.dt + excluded.dt, ct = t.ct + excluded.ct,
           qty_dt = t.qty_dt + excluded.qty_dt, qty_ct = t.qty_ct + excluded.qty_ct,
           cur_dt = t.cur_dt + excluded.cur_dt, cur_ct = t.cur_ct + excluded.cur_ct;

    delete from acc.turnover
     where company_id = (select company_id from doc.document where id = p_doc)
       and dt = 0 and ct = 0 and qty_dt = 0 and qty_ct = 0 and cur_dt = 0 and cur_ct = 0;
$$;

-- ---------------------------------------------------------------- protecții la nivel de bază de date

-- Înregistrările se scriu/șterg doar de motorul de postare (setarea de tranzacție ce.posting = 'on'),
-- niciodată în perioade închise, și nu se modifică niciodată (anulare = ștergere + recontabilizare).
create function acc.guard_entry() returns trigger
    language plpgsql as
$$
declare r acc.entry;
begin
    if tg_op = 'UPDATE' then
        raise exception 'Înregistrările contabile nu se modifică; anulați contabilizarea documentului.'
            using errcode = 'insufficient_privilege';
    end if;
    r := case when tg_op = 'DELETE' then old else new end;
    if coalesce(current_setting('ce.posting', true), '') <> 'on' then
        raise exception 'Înregistrările contabile se scriu doar prin contabilizarea documentelor.'
            using errcode = 'insufficient_privilege';
    end if;
    if core.is_period_closed(r.company_id, r.entry_date) then
        raise exception 'Perioada % este închisă.', to_char(r.entry_date, 'MM.YYYY')
            using errcode = 'check_violation';
    end if;
    return case when tg_op = 'DELETE' then old else new end;
end;
$$;
create trigger trg_entry_guard before insert or update or delete on acc.entry
    for each row execute function acc.guard_entry();
create trigger trg_entry_no_truncate before truncate on acc.entry
    for each statement execute function audit.forbid_change();

-- Documentele contabilizate nu se modifică și nu se șterg; contabilizarea/anularea doar în perioade deschise.
create function doc.guard_document() returns trigger
    language plpgsql as
$$
begin
    if tg_op = 'DELETE' then
        if old.status = 'posted' then
            raise exception 'Documentul contabilizat nu poate fi șters.' using errcode = 'insufficient_privilege';
        end if;
        if core.is_period_closed(old.company_id, old.doc_date) then
            raise exception 'Perioada % este închisă.', to_char(old.doc_date, 'MM.YYYY') using errcode = 'check_violation';
        end if;
        return old;
    end if;

    if tg_op = 'UPDATE' and old.status = 'posted' and new.status = 'posted'
       and (new.doc_date, new.number, new.company_id, new.doc_type, new.total, new.is_marked_deleted, coalesce(new.comment, ''))
           is distinct from (old.doc_date, old.number, old.company_id, old.doc_type, old.total, old.is_marked_deleted, coalesce(old.comment, '')) then
        raise exception 'Documentul este contabilizat: anulați contabilizarea înainte de modificare.'
            using errcode = 'insufficient_privilege';
    end if;

    -- orice modificare a unui document dintr-o perioadă închisă (sau mutarea într-una închisă) e interzisă
    if core.is_period_closed(new.company_id, new.doc_date)
       or (tg_op = 'UPDATE' and core.is_period_closed(old.company_id, old.doc_date)) then
        raise exception 'Perioada % este închisă.', to_char(new.doc_date, 'MM.YYYY') using errcode = 'check_violation';
    end if;

    if new.status = 'posted' and (tg_op = 'INSERT' or old.status <> 'posted')
       and coalesce(current_setting('ce.posting', true), '') <> 'on' then
        raise exception 'Documentele se contabilizează doar prin motorul de postare.' using errcode = 'insufficient_privilege';
    end if;
    if tg_op = 'UPDATE' and old.status = 'posted' and new.status <> 'posted'
       and coalesce(current_setting('ce.posting', true), '') <> 'on' then
        raise exception 'Anularea contabilizării se face doar prin motorul de postare.' using errcode = 'insufficient_privilege';
    end if;
    return new;
end;
$$;
create trigger trg_document_guard before insert or update or delete on doc.document
    for each row execute function doc.guard_document();

-- Rândurile unui document contabilizat nu se modifică.
create function doc.guard_lines() returns trigger
    language plpgsql as
$$
declare d uuid := case when tg_op = 'DELETE' then old.document_id else new.document_id end;
begin
    if exists (select 1 from doc.document where id = d and status = 'posted') then
        raise exception 'Documentul este contabilizat: rândurile nu pot fi modificate.' using errcode = 'insufficient_privilege';
    end if;
    return case when tg_op = 'DELETE' then old else new end;
end;
$$;
create trigger trg_manual_operation_line_guard before insert or update or delete on doc.manual_operation_line
    for each row execute function doc.guard_lines();
