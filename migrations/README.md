# migrations

Scripturi SQL aplicate în ordinea numelui de `CE.Infrastructure.Db.MigrationRunner` la pornirea aplicației (și în teste).
Fiecare script rulează într-o tranzacție proprie; id-ul și suma de control SHA-256 se salvează în `core.schema_migration`.

**Regulă:** un script deja aplicat nu se modifică (runner-ul refuză pornirea dacă suma de control diferă) — orice schimbare se face într-un script nou `NNNN_descriere.sql`.

| Script | Conținut |
|---|---|
| `0001_core.sql` | Schemele `core` și `audit`: valute și cursuri, utilizatori/roluri, firme, acces utilizator–firmă, setări periodice, perioade contabile (+ `core.is_period_closed`, `core.closed_through`), numerotare (`core.next_number`), `audit.log` append-only (trigger-e care interzic UPDATE/DELETE/TRUNCATE) |
| `0002_accounting.sql` | Schemele `acc`, `ref`, `doc`: tipuri de subconto, șablonul planului de conturi, planul firmei, obiecte analitice, documente, rânduri ale operației manuale, înregistrări, rulaje lunare (`acc.apply_document_turnover`), trigger-ele de protecție |
| `0003_chart_template_rm.sql` | **Generat** de `scripts/gen_chart_seed.py`: cele 536 de conturi ale planului RM din configurația 1C + `acc.copy_chart_template(company)` |
| `0004_chart_names_ro.sql` | **Generat** de `scripts/diacritics_ro.py`: diacriticele în denumirile conturilor (șablon + planurile firmelor, doar denumirile neschimbate de utilizator) |
| `0005_catalogs.sql` | Atributele nomenclatoarelor: `ref.counterparty`, `ref.contract`, `ref.bank_account`, `ref.employee`, `ref.item`, `ref.vat_rate`; tipul „unit” |
| `0006_import.sql` | `external_ref` / `source_type` pentru legătura cu sursa importului (reimport fără dubluri, reconciliere) |
| `0007_bank_cash.sql` | Extras bancar (`doc.bank_statement`, `doc.bank_statement_line`), dispoziții de casă (`doc.cash_order`), ordin de plată (`doc.payment_order`) + trigger-e de protecție |
| `0008_stock.sql` | Documente de stoc (`doc.stock_doc`, `doc.stock_doc_line`), granița secvenței (`doc.stock_sequence`) |
| `0009_vat.sql` | Seria/nr. facturii fiscale (`doc.stock_doc.fiscal_invoice_no`), rânduri scutite de TVA (`vat_exempt`) |
| `0010_fixed_assets.sql` | Fișa mijlocului fix (`ref.fixed_asset`) și rândurile documentelor de mijloace fixe (`doc.asset_line`) |
| `0011_payroll.sql` | Parametrii de salarizare periodici, scutirile angajatului, documentele de calcul și plată a salariului |
| `0012_closing.sql` | Documentele de închidere (`doc.closing_header`), structura rapoartelor financiare (`acc.report_line`) |
| `0013_import_other_kind.sql` | Tipul de subconto „Alte obiecte analitice (import 1C)” pentru nomenclatoarele vechi fără corespondent |
| `0014_accountable_attributes.sql` | Atributele gestiunilor (`ref.accountable`): tipul (depozit, magazin, secție, persoană), persoana responsabilă, adresa |
| `0015_sales_invoice_totals.sql` | Suma facturilor de vânzare contabilizate = valoarea facturii cu TVA (fără costul descărcat); înregistrările nu se ating |
| `0016_companies_roles_tax.sql` | Atributele complete ale firmei (țară, localitate, CUATM, CAEM, cod CNAS, data înregistrării, activă, regim fiscal); rolurile manager / salarizare / auditor; registrul declarațiilor fiscale `tax.declaration` cu versiuni și protecția celor transmise; câmpurile angajatului pentru IPC21 (CPAS, categoria, codul funcției) |
| `0017_irm19.sql` | Câmpurile angajatului pentru Forma IRM19: codul raporturilor de muncă la angajare (anexa nr.7), motivul eliberării (anexa nr.8), funcția cu drept la pensie în condiții speciale și data atribuirii |
| `0018_ials21.sql` | Câmpurile angajatului pentru Nota de informare IALS21: cetățenia (codul țării), codul fiscal al soțului (soției), codurile fiscale ale persoanelor întreținute |
| `0019_iu17.sql` | Codul de înregistrare al rezidentului parcului IT (`core.company.it_park_code`), antetul declarației IU17 |
| `0020_pdf_import.sql` | Импорт из PDF: schema `imp` — `imp.pdf_import` (PDF-ul original, starea, tipul, câmpurile recunoscute și verificările în jsonb) și `imp.pdf_import_document` (legătura cu documentele contabile create) |
| `0021_pdf_import_category.sql` | Импорт документов: categoria aleasă la încărcare (`imp.pdf_import.category`: bank / purchase / sales) |
| `0022_document_copy.sql` | Copierea documentelor (F9): `doc.document.copied_from_id` — trimiterea la original (trasabilitate), verificată să fie din aceeași firmă |
| `0023_entity_matching.sql` | Identificarea fără duplicate (D-091): `ref.counterparty_iban` (mai multe IBAN-uri per partener, cu sursa), `ref.item.article` (codul articolului la furnizor) |
