-- Copierea documentelor (1C: „Копировать”, F9): documentul nou păstrează o referință internă la original, pentru trasabilitate.
-- Copia este un document independent (id, număr, dată proprii, necontabilizat); referința nu leagă înregistrările contabile.
alter table doc.document add column copied_from_id uuid references doc.document(id) on delete set null;
create index ix_document_copied_from on doc.document (copied_from_id) where copied_from_id is not null;

-- copia trebuie să aparțină aceleiași firme ca originalul (documentele firmelor nu se amestecă)
create function doc.check_copy_company() returns trigger language plpgsql as $$
begin
    if new.copied_from_id is not null and not exists (
        select 1 from doc.document o where o.id = new.copied_from_id and o.company_id = new.company_id) then
        raise exception 'Documentul copiat aparține altei firme.' using errcode = 'check_violation';
    end if;
    return new;
end $$;

create trigger trg_document_copy_company before insert or update of copied_from_id, company_id on doc.document
    for each row when (new.copied_from_id is not null) execute function doc.check_copy_company();
