create schema if not exists purchasing;

create table purchasing.orders (
    id                  uuid primary key,
    number              text not null unique,
    status              text not null check (status in ('draft', 'pending_approval', 'confirmed', 'closed', 'cancelled')),
    partner_id          uuid not null,
    partner_name        text not null,
    partner_doc_type    text not null,
    partner_doc_number  text,
    issue_date          date not null,
    expected_date       date,
    notes               text,
    taxable             numeric(18,2) not null,
    exempt              numeric(18,2) not null,
    unaffected          numeric(18,2) not null,
    igv                 numeric(18,2) not null,
    total               numeric(18,2) not null,
    approval_request_id uuid,
    created_by          uuid,
    created_at          timestamptz not null default now(),
    check (total = taxable + exempt + unaffected + igv)
);

create table purchasing.order_lines (
    order_id     uuid not null references purchasing.orders(id) on delete cascade,
    line_no      int  not null,
    item_id      uuid not null,
    item_code    text not null,
    description  text not null,
    uom_code     text not null,
    warehouse_id uuid,
    kind         text not null,
    quantity     numeric(18,4) not null check (quantity > 0),
    unit_price   numeric(18,4) not null check (unit_price > 0),
    discount_pct numeric(5,2)  not null default 0 check (discount_pct between 0 and 100),
    affectation  text not null check (affectation in ('taxed', 'exempt', 'unaffected')),
    net_amount   numeric(18,2) not null check (net_amount > 0),
    primary key (order_id, line_no)
);

create table purchasing.receipts (
    id                        uuid primary key,
    number                    text not null unique,
    order_id                  uuid not null references purchasing.orders(id),
    date                      date not null,
    reference                 text,                       -- p. ej. guía de remisión del proveedor
    amount                    numeric(18,2) not null,
    journal_entry_id          uuid not null,
    journal_number            text not null,
    inventory_movement_id     uuid not null,
    inventory_number          text not null,
    reversed_at               timestamptz,
    reversal_reason           text,
    created_by                uuid,
    created_at                timestamptz not null default now()
);

create table purchasing.receipt_lines (
    receipt_id uuid not null references purchasing.receipts(id),
    line_no    int  not null,                             -- línea de la orden
    quantity   numeric(18,4) not null check (quantity > 0),
    amount     numeric(18,2) not null,
    primary key (receipt_id, line_no)
);

create table purchasing.invoices (
    id                  uuid primary key,
    order_id            uuid not null references purchasing.orders(id),
    partner_id          uuid not null,
    partner_name        text not null,
    partner_doc_number  text,
    doc_type_code       text not null,
    series              text not null,
    doc_number          bigint not null check (doc_number > 0),
    issue_date          date not null,
    due_date            date not null,
    posting_date        date not null,
    taxable             numeric(18,2) not null,
    exempt              numeric(18,2) not null,
    unaffected          numeric(18,2) not null,
    igv                 numeric(18,2) not null,
    total               numeric(18,2) not null check (total > 0),
    journal_entry_id    uuid not null,
    journal_number      text not null,
    reversed_at         timestamptz,
    reversal_reason     text,
    created_by          uuid,
    created_at          timestamptz not null default now(),
    check (total = taxable + exempt + unaffected + igv),
    check (due_date >= issue_date)
);
-- El mismo comprobante de un proveedor no se registra dos veces (salvo que el registro anterior se haya anulado).
create unique index ux_purchase_invoice_doc on purchasing.invoices (partner_id, doc_type_code, series, doc_number) where reversed_at is null;

create table purchasing.invoice_lines (
    invoice_id  uuid not null references purchasing.invoices(id),
    line_no     int  not null,                            -- línea de la orden
    item_code   text not null,
    description text not null,
    quantity    numeric(18,4) not null check (quantity > 0),
    net_amount  numeric(18,2) not null,
    affectation text not null,
    primary key (invoice_id, line_no)
);

-- Recepciones y facturas registradas no se modifican ni se borran: solo admiten marcarse como revertidas, una vez.
create function purchasing.only_reversal() returns trigger language plpgsql as $$
begin
    if tg_op <> 'UPDATE' or old.reversed_at is not null or new.reversed_at is null
       or (to_jsonb(new) - 'reversed_at' - 'reversal_reason') is distinct from (to_jsonb(old) - 'reversed_at' - 'reversal_reason') then
        raise exception 'Los documentos registrados solo se pueden revertir' using errcode = '42501';
    end if;
    return new;
end $$;
create function purchasing.immutable() returns trigger language plpgsql as $$
begin
    raise exception 'Los documentos registrados son de solo añadir' using errcode = '42501';
end $$;
create trigger receipts_guard before update or delete on purchasing.receipts for each row execute function purchasing.only_reversal();
create trigger invoices_guard before update or delete on purchasing.invoices for each row execute function purchasing.only_reversal();
create trigger receipt_lines_immutable before update or delete on purchasing.receipt_lines for each row execute function purchasing.immutable();
create trigger invoice_lines_immutable before update or delete on purchasing.invoice_lines for each row execute function purchasing.immutable();
create trigger receipts_no_truncate before truncate on purchasing.receipts for each statement execute function purchasing.immutable();
create trigger invoices_no_truncate before truncate on purchasing.invoices for each statement execute function purchasing.immutable();
