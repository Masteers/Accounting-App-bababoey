-- 0021_pdf_import_category.sql — Документы → Импорт документов: categoria aleasă de utilizator la încărcare
-- (bank = documente bancare, purchase = achiziții / intrări, sales = vânzări / ieșiri). Importurile vechi rămân fără categorie.

alter table imp.pdf_import add column category text check (category in ('bank', 'purchase', 'sales'));
create index ix_pdf_import_category on imp.pdf_import (company_id, category, imported_at desc);
