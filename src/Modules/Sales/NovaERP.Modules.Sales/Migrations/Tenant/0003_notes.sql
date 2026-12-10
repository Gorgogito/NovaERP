-- Notas de crédito (07) y débito (08) sobre facturas y boletas emitidas. Como los comprobantes, no se modifican ni se borran.
create table sales.notes (
    id                    uuid primary key,
    doc_type_code         text not null check (doc_type_code in ('07', '08')),
    number                text not null,
    invoice_id            uuid not null references sales.invoices(id),
    reason_code           text not null,
    reason                text not null check (length(btrim(reason)) > 0),
    issue_date            date not null,
    taxable               numeric(18,2) not null,
    exempt                numeric(18,2) not null,
    unaffected            numeric(18,2) not null,
    igv                   numeric(18,2) not null,
    total                 numeric(18,2) not null check (total > 0),
    cost_of_sales         numeric(18,2) not null default 0,   -- costo devuelto al inventario
    journal_entry_id      uuid not null,
    journal_number        text not null,
    inventory_movement_id uuid,
    inventory_number      text,
    created_by            uuid,
    created_at            timestamptz not null default now(),
    unique (doc_type_code, number),
    check (total = taxable + exempt + unaffected + igv)
);
create index ix_notes_invoice on sales.notes (invoice_id);

create table sales.note_lines (
    note_id         uuid not null references sales.notes(id),
    line_no         int  not null,
    invoice_line_no int,                                        -- null en notas de débito
    item_code       text not null,
    description     text not null,
    uom_code        text not null,
    quantity        numeric(18,4) not null check (quantity > 0),
    returned_qty    numeric(18,4) not null default 0,           -- cantidad que consume de la línea original
    unit_value      numeric(18,6) not null,
    affectation     text not null check (affectation in ('taxed', 'exempt', 'unaffected')),
    net_amount      numeric(18,2) not null check (net_amount >= 0),
    cost_value      numeric(18,2) not null default 0,
    primary key (note_id, line_no)
);

create trigger notes_immutable before update or delete on sales.notes for each row execute function sales.immutable();
create trigger note_lines_immutable before update or delete on sales.note_lines for each row execute function sales.immutable();
create trigger notes_no_truncate before truncate on sales.notes for each statement execute function sales.immutable();
create trigger note_lines_no_truncate before truncate on sales.note_lines for each statement execute function sales.immutable();
