-- 0011_payroll.sql — Etapa 8: salarii.
-- Cotele legale NU sunt constante în cod: sunt parametri periodici per firmă (core.payroll_param), cu sursa notată.
-- Contabilizarea urmează înregistrările reale 1C (ЗарплатаНачисление / ЗарплатаВыплата) din bazele analizate:
-- Dt 711.x/713.1.x Ct 531.1 (brut), Dt cheltuieli Ct 533.1.1 (CNAS angajator), Dt 531.1 Ct 534.2.1 (impozit pe venit),
-- Dt 531.1 Ct 533.2 (prima CNAM), Dt 531.1 Ct 244.2 / 241.1 (plata).

create table core.payroll_param (
    company_id  uuid not null references core.company(id),
    key         text not null check (key in ('income_tax_rate', 'cnam_employee_rate', 'cnas_employer_rate', 'personal_exemption_year',
                                             'increased_exemption_year', 'spouse_exemption_year', 'dependent_exemption_year',
                                             'exemption_income_limit_year')),
    valid_from  date not null,
    value       numeric(18,4) not null check (value >= 0),
    source      text,                                   -- de unde provine valoarea (lege, site, „valoare implicită de verificat”)
    changed_at  timestamptz not null default now(),
    changed_by  uuid references core.app_user(id),
    primary key (company_id, key, valid_from)
);

alter table ref.employee add column personal_exemption boolean not null default true;
alter table ref.employee add column increased_exemption boolean not null default false;
alter table ref.employee add column spouse_exemption boolean not null default false;
alter table ref.employee add column dependents numeric(2,0) not null default 0 check (dependents >= 0);
alter table ref.employee add column expense_account_id uuid references acc.account(id);

create table doc.payroll_header (
    document_id         uuid primary key references doc.document(id) on delete cascade,
    month               date not null check (extract(day from month) = 1),
    payment_account_id  uuid references acc.account(id)          -- plata: 244.2 / 241.1 / 242.1
);

create table doc.payroll_line (
    document_id         uuid not null references doc.document(id) on delete cascade,
    line_no             integer not null check (line_no > 0),
    employee_id         uuid not null references ref.analytic(id),
    expense_account_id  uuid references acc.account(id),
    norm_days           numeric(4,1) not null default 0,
    worked_days         numeric(4,1) not null default 0,
    base_salary         numeric(18,2) not null default 0,
    bonus               numeric(18,2) not null default 0,
    gross               numeric(18,2) not null default 0,
    cnam                numeric(18,2) not null default 0,
    exemption           numeric(18,2) not null default 0,
    income_tax          numeric(18,2) not null default 0,
    cnas                numeric(18,2) not null default 0,
    net                 numeric(18,2) not null default 0,     -- calcul: de plată; plată: suma plătită
    primary key (document_id, line_no),
    check (worked_days <= norm_days or norm_days = 0)
);
create index ix_payroll_line_employee on doc.payroll_line (employee_id);

create trigger trg_payroll_header_guard before insert or update or delete on doc.payroll_header
    for each row execute function doc.guard_lines();
create trigger trg_payroll_line_guard before insert or update or delete on doc.payroll_line
    for each row execute function doc.guard_lines();
