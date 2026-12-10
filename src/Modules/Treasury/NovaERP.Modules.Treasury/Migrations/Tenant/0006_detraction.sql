-- Detracción (SPOT): parte del documento que se deposita en la cuenta del Banco de la Nación del proveedor.
alter table treasury.open_items add column detraction_amount numeric(18,2) not null default 0;
alter table treasury.payments drop constraint payments_method_check;
alter table treasury.payments add constraint payments_method_check check (method in ('cash', 'transfer', 'check', 'card', 'detraction', 'other'));
