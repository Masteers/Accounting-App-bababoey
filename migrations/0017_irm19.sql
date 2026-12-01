-- 0017: datele din fișa angajatului necesare Formei IRM19 (Ordinul MF nr.126 din 04.10.2017, anexele 3, 4, 7, 8).
-- Codurile admise sunt cele din clasificatoarele oficiale: anexa nr.7 (raporturile de muncă) și anexa nr.8 (motivele eliberării),
-- în redacția consolidată publicată de SFS (citită la 01.12.2026). Detalii: docs/TAX_DECLARATIONS.md, D-075.

-- col.8 la angajare: 01 nedeterminată, 05 determinată, 06 / 07 aceleași pentru militari (anexa nr.7)
alter table ref.employee add column employment_code text check (employment_code in ('01', '05', '06', '07'));
-- col.9 la eliberare: codul motivului (anexa nr.8)
alter table ref.employee add column dismissal_reason text
    check (dismissal_reason in ('111', '112', '113', '114', '115', '116', '211', '311', '312', '313', '314', '411', '412', '413'));
-- col.11 / col.12: funcția care acordă dreptul la pensie în condiții speciale (clasificatorul CNAS) și data atribuirii
alter table ref.employee add column special_function_code text;
alter table ref.employee add column special_function_date date;
