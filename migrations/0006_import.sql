-- 0006_import.sql — legătura documentelor și obiectelor cu sursa din care au fost importate (1C 7.7).
-- external_ref = identificatorul din sursă (ex. „1C77:DOC:MZ”); permite reimportul fără dubluri și reconcilierea.

alter table doc.document add column external_ref text;
alter table doc.document add column source_type text;   -- tipul documentului în sursă (ex. „ОбработкаБанка”)
create unique index ux_document_external on doc.document (company_id, external_ref) where external_ref is not null;

alter table ref.analytic add column external_ref text;
create unique index ux_analytic_external on ref.analytic (company_id, kind_code, external_ref) where external_ref is not null;

alter table acc.account add column external_ref text;
alter table core.company add column external_ref text;
