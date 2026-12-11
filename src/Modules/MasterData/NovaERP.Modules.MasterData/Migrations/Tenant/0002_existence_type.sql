-- Tabla 5 de SUNAT: 01 mercadería, 02 producto terminado, 03 materias primas, 04 envases, 05 suministros, 99 otros.
alter table masterdata.items add column existence_type text not null default '01' check (existence_type in ('01', '02', '03', '04', '05', '99'));
