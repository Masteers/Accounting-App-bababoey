-- 0012_closing.sql — Etapa 9: închiderea perioadei și situațiile financiare.
-- Închiderea urmează documentul 1C ЗакрытиеКвартала (date Alexcon): Dt 351 Ct 7xx, Dt 6xx Ct 351, apoi Dt 351 Ct 333.1 / Dt 333.2 Ct 351.

create table doc.closing_header (
    document_id        uuid primary key references doc.document(id) on delete cascade,
    kind               text not null check (kind in ('income_expense', 'fx_revaluation', 'result_transfer')),
    result_account_id  uuid references acc.account(id),      -- 351 (închidere) / 332.1 (transferul rezultatului)
    transfer_net       boolean not null default true,         -- închidere: trece și rezultatul net în 333.1 / 333.2
    fx_gain_account_id uuid references acc.account(id),       -- reevaluare: 622.1
    fx_loss_account_id uuid references acc.account(id)        -- reevaluare: 722.1
);
create trigger trg_closing_header_guard before insert or update or delete on doc.closing_header
    for each row execute function doc.guard_lines();

-- Structura rapoartelor financiare: linii cu formule (date, nu cod) — se pot adapta la formularele oficiale.
-- Formula: termeni separați prin spațiu: [+|-]BAL:<prefix> (sold net Dt−Ct la sfârșitul perioadei),
-- [+|-]CT:<prefix> (rulaj creditor − debitor în perioadă, fără închiderea pe 351), [+|-]DT:<prefix> (rulaj debitor − creditor),
-- [+|-]L:<cod linie> (valoarea altei linii). Prefixul se potrivește pe codul contului („211” → 211, 211.1, …).
create table acc.report_line (
    id          uuid primary key,
    company_id  uuid not null references core.company(id),
    report      text not null check (report in ('BS', 'PL')),
    sort        integer not null,
    code        text not null,
    name        text not null,
    formula     text not null,
    is_total    boolean not null default false,
    unique (company_id, report, code)
);
