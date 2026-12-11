-- Compras en moneda extranjera: documentos en su moneda; el inventario y el diario en soles.
alter table purchasing.orders add column currency_code text not null default 'PEN';
alter table purchasing.receipts add column exchange_rate numeric(12,6) not null default 1 check (exchange_rate > 0);
alter table purchasing.receipt_lines add column local_amount numeric(18,2);          -- soles; nulo = igual a amount
alter table purchasing.invoices add column currency_code text not null default 'PEN';
alter table purchasing.invoices add column exchange_rate numeric(12,6) not null default 1 check (exchange_rate > 0);
alter table purchasing.invoice_lines add column local_cleared numeric(18,2);         -- soles saldados de «por facturar»; nulo = net_amount
