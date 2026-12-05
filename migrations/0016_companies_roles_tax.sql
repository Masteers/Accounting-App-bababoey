-- 0016_companies_roles_tax.sql — atributele complete ale firmei, rolurile noi și registrul declarațiilor fiscale.

-- ---------------------------------------------------------------- firma (Справочник: Организации)
alter table core.company add column country           char(2) not null default 'MD' check (country ~ '^[A-Z]{2}$');
alter table core.company add column locality          text;
alter table core.company add column cuatm             text check (cuatm ~ '^[0-9]{4}$');      -- codul localității (CUATM), cerut de IPC21
alter table core.company add column caem              text;                                   -- genul principal de activitate (CAEM), IPC21 / VEN12
alter table core.company add column cnas_code         text;                                   -- codul CNAS al plătitorului, IPC21
alter table core.company add column registration_date date;
alter table core.company add column is_active         boolean not null default true;
alter table core.company add column tax_regime        text not null default 'general'
    check (tax_regime in ('general', 'it_park', 'single_tax', 'individual', 'other'));        -- regimul fiscal (eligibilitatea declarațiilor)

-- ---------------------------------------------------------------- roluri noi (drepturile sunt în cod: Permissions)
insert into core.role (code, name_ro) values
    ('manager', 'Manager'),
    ('payroll', 'Responsabil salarizare'),
    ('auditor', 'Auditor (doar citire, inclusiv audit)')
on conflict (code) do nothing;

-- ---------------------------------------------------------------- declarații fiscale
create schema if not exists tax;

-- Fiecare rând = o versiune a unei declarații. Valorile se îngheață la generare (nu se schimbă când se modifică documentele);
-- recalcularea creează o versiune nouă. Stările „transmisă / acceptată / respinsă” se pun doar manual, cu referința primită de la SFS.
create table tax.declaration (
    id              uuid primary key,
    company_id      uuid not null references core.company(id),
    form_code       text not null,                       -- TVA12, VEN12, IPC21 ...
    form_version    text not null,                       -- actul / versiunea formularului oficial folosit
    period_start    date not null,
    period_end      date not null check (period_end >= period_start),
    version         integer not null check (version > 0),
    status          text not null check (status in ('draft', 'generated', 'validated', 'ready', 'submitted', 'accepted', 'rejected', 'corrected')),
    kind            text not null default 'primary' check (kind in ('primary', 'correction')),
    data            jsonb not null,                      -- boxele / rândurile: cod → valoare, sursă, manual
    annexes         jsonb not null default '{}'::jsonb,  -- anexele (liste de facturi, angajați ...)
    issues          jsonb not null default '[]'::jsonb,  -- erori blocante și avertismente la ultima verificare
    submission_ref  text,                                -- numărul / confirmarea primită din sistemul oficial (introdus de utilizator)
    note            text,
    generated_at    timestamptz not null default now(),
    generated_by    uuid references core.app_user(id),
    status_at       timestamptz not null default now(),
    status_by       uuid references core.app_user(id),
    unique (company_id, form_code, period_start, version)
);
create index ix_declaration_company on tax.declaration (company_id, form_code, period_start);

-- o declarație transmisă sau acceptată nu se mai modifică (doar starea poate avansa)
create function tax.guard_declaration() returns trigger language plpgsql as
$$
begin
    if tg_op = 'DELETE' then
        if old.status in ('submitted', 'accepted', 'rejected') then
            raise exception 'Declarația transmisă nu se șterge.' using errcode = 'check_violation';
        end if;
        return old;
    end if;
    if old.status in ('submitted', 'accepted') and (new.data <> old.data or new.annexes <> old.annexes or new.period_start <> old.period_start) then
        raise exception 'Declarația transmisă nu se modifică; se creează o declarație de corectare.' using errcode = 'check_violation';
    end if;
    return new;
end;
$$;
create trigger trg_declaration_guard before update or delete on tax.declaration
    for each row execute function tax.guard_declaration();

-- ---------------------------------------------------------------- angajați: datele cerute de IPC21 (Tabelul nr.2)
alter table ref.employee add column cpas text check (cpas ~ '^[0-9]{13}$');   -- codul personal de asigurare socială
alter table ref.employee add column insured_category text;                    -- categoria persoanei asigurate (clasificatorul CNAS)
alter table ref.employee add column function_code text;                       -- codul funcției (CORM)
