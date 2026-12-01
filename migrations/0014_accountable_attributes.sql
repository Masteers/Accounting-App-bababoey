-- 0014_accountable_attributes.sql — atributele gestiunilor (analog „Склады”: МОЛ, вид склада)
-- Nomenclatorul „accountable” (gestionari / titulari de avans) primește tipul locului și persoana responsabilă.
-- Elementele existente rămân fără valori (nu se ghicește tipul): utilizatorul le completează.

create table ref.accountable (
    id           uuid primary key references ref.analytic(id) on delete cascade,
    place_kind   text check (place_kind in ('warehouse', 'shop', 'production', 'person')),
    responsible  text,
    address      text
);
