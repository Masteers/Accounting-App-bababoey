-- 0009_vat.sql — Etapa 6: date pentru evidența TVA.
-- fiscal_invoice_no: seria și numărul facturii fiscale (emise de furnizor sau atribuite de SFS / e-Factura) pentru livrări;
-- vat_exempt: livrare/procurare scutită de TVA (diferită de cota 0%).

alter table doc.stock_doc add column fiscal_invoice_no text;
alter table doc.stock_doc_line add column vat_exempt boolean not null default false;
alter table doc.stock_doc_line add constraint ck_exempt_no_vat check (not vat_exempt or vat_amount = 0);
