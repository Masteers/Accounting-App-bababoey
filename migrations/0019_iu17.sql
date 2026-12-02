-- 0019: Declarația cu privire la impozitul unic (Forma IU17, Ordinul MF nr.135 din 06.11.2017): codul de înregistrare al rezidentului
-- parcului pentru tehnologia informației (antetul declarației). D-077.
alter table core.company add column it_park_code text;
