-- Anulaciones aplicadas (la baja fue aceptada): guarda los movimientos que revirtieron la venta o la nota.
create table sales.voidings (
    source_id             uuid primary key,          -- factura, boleta o nota
    reason                text not null,
    journal_entry_id      uuid not null,
    journal_number        text not null,
    inventory_movement_id uuid,
    inventory_number      text,
    created_by            uuid,
    created_at            timestamptz not null default now()
);
create trigger voidings_immutable before update or delete on sales.voidings for each row execute function sales.immutable();
create trigger voidings_no_truncate before truncate on sales.voidings for each statement execute function sales.immutable();
