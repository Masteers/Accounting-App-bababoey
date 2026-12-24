-- Firme-arhivă (D-095): istoricul dintr-o bază 1C veche a aceleiași firme se păstrează ca firmă separată, legată de firma activă.
-- Doar adăugări: nicio dată existentă nu se modifică. Codul fiscal rămâne unic între firmele active, care nu sunt arhive.
alter table core.company add column archive_of uuid references core.company(id);
comment on column core.company.archive_of is 'Firma activă a cărei arhivă este (bază 1C veche, perioadă anterioară); null = firmă obișnuită';

drop index core.ux_company_fiscal_code;
create unique index ux_company_fiscal_code on core.company (fiscal_code)
    where fiscal_code is not null and not is_marked_deleted and archive_of is null;
create index ix_company_archive_of on core.company (archive_of) where archive_of is not null;
