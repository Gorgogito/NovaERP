-- Retención y percepción del IGV de cada documento cobrado o pagado, con el número del comprobante que las sustenta.
alter table treasury.applications add column retention numeric(18,2) not null default 0, add column perception numeric(18,2) not null default 0, add column certificate text;
