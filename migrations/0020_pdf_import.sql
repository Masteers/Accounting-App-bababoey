-- 0020_pdf_import.sql — Документы → Импорт из PDF: documentele PDF încărcate, rezultatul recunoașterii și al verificărilor.
-- Fișierul original se păstrează nemodificat în baza de date (aceleași drepturi și copii de siguranță ca restul datelor);
-- istoricul modificărilor se scrie în audit.log (object_type = 'pdf_import'). Documentul contabil creat din import
-- este un document obișnuit (doc.document) cu external_ref = 'PDF:<id import>'.

create schema if not exists imp;

create table imp.pdf_import (
    id                   uuid        primary key,
    company_id           uuid        not null references core.company(id),
    file_name            text        not null check (length(trim(file_name)) > 0),
    file_sha256          text        not null check (file_sha256 ~ '^[0-9a-f]{64}$'),
    file_size            integer     not null check (file_size > 0),
    file_data            bytea       not null,                      -- PDF-ul original, octet cu octet
    page_count           integer,
    status               text        not null check (status in ('loaded', 'recognized', 'needs_review', 'verified', 'error', 'created', 'posted')),
    doc_kind             text        check (doc_kind in ('bank_statement', 'payment_order', 'purchase_invoice', 'sales_invoice', 'proforma', 'foreign', 'unknown')),
    text_source          text        check (text_source in ('text', 'ocr', 'mixed')),
    -- câmpurile principale (pentru lista importurilor și căutarea duplicatelor); detaliile sunt în `recognition`
    doc_number           text,
    doc_date             date,
    partner_name         text,
    partner_fiscal_code  text,
    amount               numeric(18,2),
    vat_amount           numeric(18,2),
    currency_code        char(3)     references core.currency(code),
    recognition          jsonb,                                     -- câmpurile extrase: valoare, încredere, sursă, pagină, zonă
    checks               jsonb       not null default '[]'::jsonb,  -- rezultatul verificărilor (erori, avertismente, confirmări)
    error                text,
    imported_at         timestamptz not null default now(),
    imported_by          uuid        references core.app_user(id),
    updated_at           timestamptz,
    updated_by           uuid        references core.app_user(id),
    row_version          integer     not null default 1
);
-- același fișier (aceeași sumă SHA-256) nu se încarcă de două ori în aceeași firmă
create unique index ux_pdf_import_file on imp.pdf_import (company_id, file_sha256);
create index ix_pdf_import_company on imp.pdf_import (company_id, imported_at desc);
create index ix_pdf_import_lookup on imp.pdf_import (company_id, partner_fiscal_code, doc_number);

-- documentele contabile create din import: o factură → un document; un extras bancar → câte un extras pe fiecare zi (ca în 1C)
create table imp.pdf_import_document (
    import_id    uuid not null references imp.pdf_import(id) on delete cascade,
    document_id  uuid not null unique references doc.document(id) on delete cascade,
    doc_date     date not null,
    primary key (import_id, document_id)
);
