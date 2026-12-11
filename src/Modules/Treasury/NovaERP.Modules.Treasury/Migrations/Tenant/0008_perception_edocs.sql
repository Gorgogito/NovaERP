-- Percepción incluida en el documento (venta al contado) y comprobante de retención o percepción que emite el movimiento.
alter table treasury.open_items add column perception_amount numeric(18,2) not null default 0;
alter table treasury.payments add column edoc_number text;
