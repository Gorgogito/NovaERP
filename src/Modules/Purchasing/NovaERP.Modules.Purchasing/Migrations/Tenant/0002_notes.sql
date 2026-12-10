-- Notas de crédito (07) y débito (08) del proveedor sobre una factura registrada.
create table purchasing.notes (
    id                    uuid primary key,
    invoice_id            uuid not null references purchasing.invoices(id),
    partner_id            uuid not null,
    doc_type_code         text not null check (doc_type_code in ('07', '08')),
    series                text not null,
    doc_number            bigint not null check (doc_number > 0),
    reason                text not null check (reason in ('return', 'discount', 'price_increase')),
    description           text,
    issue_date            date not null,
    posting_date          date not null,
    taxable               numeric(18,2) not null,
    exempt                numeric(18,2) not null,
    unaffected            numeric(18,2) not null,
    igv                   numeric(18,2) not null,
    total                 numeric(18,2) not null check (total > 0),
    journal_entry_id      uuid not null,
    journal_number        text not null,
    inventory_movement_id uuid,
    inventory_number      text,
    reversed_at           timestamptz,
    reversal_reason       text,
    created_by            uuid,
    created_at            timestamptz not null default now(),
    check (total = taxable + exempt + unaffected + igv)
);
create unique index ux_purchase_note_doc on purchasing.notes (partner_id, doc_type_code, series, doc_number) where reversed_at is null;
create index ix_purchase_notes_invoice on purchasing.notes (invoice_id);

create table purchasing.note_lines (
    note_id    uuid not null references purchasing.notes(id),
    line_no    int  not null,                              -- línea de la factura
    quantity   numeric(18,4) not null default 0 check (quantity >= 0),
    net_amount numeric(18,2) not null check (net_amount > 0),
    primary key (note_id, line_no)
);

create trigger notes_guard before update or delete on purchasing.notes for each row execute function purchasing.only_reversal();
create trigger note_lines_immutable before update or delete on purchasing.note_lines for each row execute function purchasing.immutable();
create trigger notes_no_truncate before truncate on purchasing.notes for each statement execute function purchasing.immutable();
