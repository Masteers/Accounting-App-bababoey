-- Identificarea firmelor și a articolelor fără duplicate (D-091). Doar adăugări: nicio dată existentă nu se modifică.

-- Conturile bancare ale partenerilor: un partener poate avea mai multe IBAN-uri. ref.counterparty.iban rămâne contul principal;
-- IBAN-urile noi găsite în documente (facturi, extrase, ordine de plată) se adaugă aici, fără a suprascrie contul principal.
create table ref.counterparty_iban (
    id              uuid primary key,
    company_id      uuid not null references core.company(id) on delete cascade,
    counterparty_id uuid not null references ref.counterparty(id) on delete cascade,
    iban            text not null check (iban ~ '^[A-Z0-9]{5,34}$'),
    bank_code       text,
    bank_name       text,
    source          text not null,                 -- ex. „import PDF: EBO000017472.pdf”, „introdus manual”
    created_at      timestamptz not null default now(),
    created_by      uuid references core.app_user(id),
    unique (counterparty_id, iban)
);
create index ix_counterparty_iban_lookup on ref.counterparty_iban (company_id, iban);
create index ix_counterparty_iban_main on ref.counterparty (iban) where iban is not null;

-- Codul articolului la furnizor (ex. „164004395R” din e-Factura): identifică articolul la importurile următoare
alter table ref.item add column article text;
create index ix_item_article on ref.item (article) where article is not null;
