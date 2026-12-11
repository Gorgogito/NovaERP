-- Una nota de crédito puede reducir la percepción aún no cobrada y la detracción aún sin depositar del documento que ajusta
-- (docs/contabilidad/decisiones-contables-2026-12-11.md, A5). Se guarda lo reducido para devolverlo si la nota se anula.
alter table treasury.adjustments add column perception_reduction numeric(18,2) not null default 0;
alter table treasury.adjustments add column detraction_reduction numeric(18,2) not null default 0;
