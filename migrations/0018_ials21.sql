-- 0018: datele din fișa angajatului necesare Notei de informare IALS21 (Ordinul MF nr.95 din 30.07.2020, anexele nr.1–3).
-- Detalii: docs/TAX_DECLARATIONS.md, D-076.

-- col.7: codul țării de cetățenie (anexa nr.3, ISO 3166-1 alpha-3); nu se completează pentru cetățenii Republicii Moldova
alter table ref.employee add column citizenship text check (citizenship ~ '^[A-Z]{3}$');
-- col.4: codul fiscal al soțului (soției), doar dacă angajatul beneficiază de scutirea pentru soț (soție)
alter table ref.employee add column spouse_fiscal_code text check (spouse_fiscal_code ~ '^[0-9]{13}$');
-- anexa „Informația privind persoanele întreținute”, col.3: codurile fiscale ale persoanelor întreținute (separate prin virgulă)
alter table ref.employee add column dependents_codes text check (dependents_codes ~ '^[0-9]{13}([ ,;]+[0-9]{13})*$');
