-- Fecha en que se pagó el IGV de la liquidación en aduana: desde ella nace el crédito fiscal y con ella se anota la DAM en el registro de compras
-- (docs/contabilidad/decisiones-contables-2026-12-11.md, B3). Sin dato, la de la DAM.
alter table purchasing.imports add column igv_paid_date date;
