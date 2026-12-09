create schema if not exists inventory;

create table inventory.warehouses (
    id        uuid primary key,
    code      text not null unique check (code ~ '^[A-Z0-9]{1,10}$'),
    name      text not null check (length(btrim(name)) > 0),
    is_active boolean not null default true
);

-- Saldo vigente por artículo y almacén (se bloquea con FOR UPDATE al registrar movimientos).
create table inventory.balances (
    item_id      uuid not null,                       -- artículo de datos maestros (sin FK: otro módulo)
    warehouse_id uuid not null references inventory.warehouses(id),
    quantity     numeric(18,4) not null default 0 check (quantity >= 0),
    value        numeric(18,2) not null default 0 check (value >= 0),
    primary key (item_id, warehouse_id),
    check (quantity > 0 or value = 0)
);

create table inventory.movements (
    id            uuid primary key,
    number        text not null unique,
    kind          text not null check (kind in ('receipt', 'issue', 'transfer', 'adjustment_in', 'adjustment_out', 'reversal')),
    movement_date date not null,
    reason        text,
    source_type   text not null default 'manual',
    source_ref    text,
    reverses_id   uuid unique references inventory.movements(id),
    created_by    uuid,
    created_at    timestamptz not null default now()
);

-- Kardex: una fila por efecto sobre (artículo, almacén), con el saldo resultante.
create table inventory.ledger (
    id            bigint generated always as identity primary key,
    movement_id   uuid not null references inventory.movements(id),
    line_no       int  not null,
    item_id       uuid not null,
    warehouse_id  uuid not null references inventory.warehouses(id),
    movement_date date not null,
    qty_delta     numeric(18,4) not null check (qty_delta <> 0),
    value_delta   numeric(18,2) not null,
    unit_cost     numeric(18,6) not null check (unit_cost >= 0),
    balance_qty   numeric(18,4) not null check (balance_qty >= 0),
    balance_value numeric(18,2) not null check (balance_value >= 0),
    unique (movement_id, line_no)
);
create index ix_ledger_key on inventory.ledger (item_id, warehouse_id, id);

create function inventory.immutable() returns trigger language plpgsql as $$
begin
    raise exception 'El kardex es de solo añadir: use una reversa para corregir' using errcode = '42501';
end $$;
create trigger movements_immutable before update or delete on inventory.movements for each row execute function inventory.immutable();
create trigger ledger_immutable    before update or delete on inventory.ledger    for each row execute function inventory.immutable();
create trigger movements_no_truncate before truncate on inventory.movements for each statement execute function inventory.immutable();
create trigger ledger_no_truncate    before truncate on inventory.ledger    for each statement execute function inventory.immutable();
