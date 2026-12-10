-- «Reemitir» un comprobante o nota rechazado: el nuevo recuerda a cuál reemplaza y cuándo ocurrió la operación.
alter table sales.invoices add column replaces_id uuid unique references sales.invoices(id), add column operation_date date;
alter table sales.notes add column replaces_id uuid unique references sales.notes(id), add column operation_date date;
