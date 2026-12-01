-- 0015_sales_invoice_totals.sql — corectarea sumei facturilor de vânzare contabilizate
-- Până acum, la contabilizare suma documentului devenea suma tuturor înregistrărilor, deci la factura de vânzare
-- includea și costul mărfurilor descărcate (ex. 720 + 400 = 1 120). Suma corectă este valoarea facturii cu TVA.
-- Înregistrările contabile nu se modifică; se corectează doar coloana `total` din antet, numai în perioadele deschise.

select set_config('ce.posting', 'on', true);

update doc.document d
   set total = s.total
  from (select l.document_id, sum(l.amount + l.vat_amount) as total
          from doc.stock_doc_line l group by l.document_id) s
 where s.document_id = d.id
   and d.doc_type = 'sales_invoice'
   and d.total <> s.total
   and not core.is_period_closed(d.company_id, d.doc_date);   -- perioadele închise nu se ating
