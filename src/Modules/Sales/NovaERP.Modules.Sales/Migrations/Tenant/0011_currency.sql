-- Moneda extranjera: los importes del documento van en su moneda; el tipo de cambio (venta SBS) convierte a soles.
alter table sales.orders add column currency_code text not null default 'PEN';
alter table sales.invoices add column currency_code text not null default 'PEN';
alter table sales.invoices add column exchange_rate numeric(12,6) not null default 1 check (exchange_rate > 0);
alter table sales.notes add column currency_code text not null default 'PEN';
alter table sales.notes add column exchange_rate numeric(12,6) not null default 1 check (exchange_rate > 0);
