-- Percepción cobrada en la venta al contado.
alter table sales.invoices add column perception_regime text, add column perception_rate numeric(6,4), add column perception_amount numeric(18,2) not null default 0;
