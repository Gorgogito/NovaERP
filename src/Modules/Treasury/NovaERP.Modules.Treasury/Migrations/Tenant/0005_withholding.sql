-- Retención que se practica al pagar un documento (p. ej. cuarta categoría).
alter table treasury.open_items add column withholding_rate numeric(6,4) not null default 0, add column withholding_account text;
