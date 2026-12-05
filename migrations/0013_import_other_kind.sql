-- 0013_import_other_kind.sql — tip de subconto generic pentru nomenclatoarele 1C fără echivalent direct
-- (ex. „Склады”, „ВидыДеятельности” din configurațiile vechi), folosit doar de importator.
insert into acc.subconto_kind (code, name_ro, name_1c, sort) values
    ('other', 'Alte obiecte analitice (import 1C)', '—', 270);
