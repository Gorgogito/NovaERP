create schema if not exists sales;

create table sales.orders (
    id                  uuid primary key,
    number              text not null unique,
    doc_type            text not null check (doc_type in ('quotation', 'order')),
    status              text not null check (status in ('draft', 'pending_approval', 'confirmed', 'invoiced', 'converted', 'cancelled')),
    partner_id          uuid not null,
    partner_name        text not null,
    partner_doc_type    text not null,
    partner_doc_number  text,
    issue_date          date not null,
    valid_until         date,
    notes               text,
    quotation_id        uuid references sales.orders(id),
    taxable             numeric(18,2) not null,
    exempt              numeric(18,2) not null,
    unaffected          numeric(18,2) not null,
    igv                 numeric(18,2) not null,
    igv_rate            numeric(6,4)  not null,
    total               numeric(18,2) not null,
    approval_request_id uuid,
    created_by          uuid,
    created_at          timestamptz not null default now(),
    confirmed_at        timestamptz,
    check (total = taxable + exempt + unaffected + igv)
);
create index ix_orders_status on sales.orders (status);

create table sales.order_lines (
    order_id     uuid not null references sales.orders(id) on delete cascade,
    line_no      int  not null,
    item_id      uuid not null,
    item_code    text not null,
    description  text not null,
    uom_code     text not null,
    warehouse_id uuid,
    kind         text not null,
    quantity     numeric(18,4) not null check (quantity > 0),
    unit_price   numeric(18,4) not null check (unit_price >= 0),
    discount_pct numeric(5,2)  not null default 0 check (discount_pct between 0 and 100),
    affectation  text not null check (affectation in ('taxed', 'exempt', 'unaffected')),
    net_amount   numeric(18,2) not null check (net_amount >= 0),
    primary key (order_id, line_no)
);

create table sales.invoices (
    id                  uuid primary key,
    number              text not null unique,
    order_id            uuid not null unique references sales.orders(id),   -- un pedido se factura una sola vez
    partner_id          uuid not null,
    partner_name        text not null,
    partner_doc_type    text not null,
    partner_doc_number  text,
    issue_date          date not null,
    due_date            date not null,
    taxable             numeric(18,2) not null,
    exempt              numeric(18,2) not null,
    unaffected          numeric(18,2) not null,
    igv                 numeric(18,2) not null,
    total               numeric(18,2) not null check (total > 0),
    cost_of_sales       numeric(18,2) not null default 0,
    journal_entry_id    uuid,
    journal_number      text,
    inventory_movement_id uuid,
    inventory_number    text,
    created_by          uuid,
    created_at          timestamptz not null default now(),
    check (total = taxable + exempt + unaffected + igv),
    check (due_date >= issue_date)
);

create table sales.invoice_lines (
    invoice_id   uuid not null references sales.invoices(id) on delete cascade,
    line_no      int  not null,
    item_code    text not null,
    description  text not null,
    quantity     numeric(18,4) not null,
    unit_price   numeric(18,4) not null,
    discount_pct numeric(5,2)  not null,
    affectation  text not null,
    net_amount   numeric(18,2) not null,
    cost_value   numeric(18,2) not null default 0,
    primary key (invoice_id, line_no)
);

-- Los comprobantes emitidos no se modifican ni se borran (la corrección será una nota de crédito).
create function sales.immutable() returns trigger language plpgsql as $$
begin
    raise exception 'Los comprobantes emitidos son de solo añadir' using errcode = '42501';
end $$;
create trigger invoices_immutable before update or delete on sales.invoices for each row execute function sales.immutable();
create trigger invoice_lines_immutable before update or delete on sales.invoice_lines for each row execute function sales.immutable();
create trigger invoices_no_truncate before truncate on sales.invoices for each statement execute function sales.immutable();
create trigger invoice_lines_no_truncate before truncate on sales.invoice_lines for each statement execute function sales.immutable();
