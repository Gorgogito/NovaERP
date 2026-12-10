create schema if not exists treasury;

create table treasury.open_items (
    id           uuid primary key,
    source_id    uuid not null unique,
    kind         text not null check (kind in ('receivable', 'payable')),
    partner_id   uuid not null,
    partner_name text not null,
    doc_type     text not null,
    number       text not null,
    issue_date   date not null,
    due_date     date not null,
    amount       numeric(18,2) not null check (amount > 0),
    account_code text not null,
    on_hold      boolean not null default false,
    cancelled_at timestamptz,
    created_at   timestamptz not null default now()
);
create index ix_open_items on treasury.open_items (kind, partner_id);

create table treasury.adjustments (
    source_id    uuid primary key,
    open_item_id uuid not null references treasury.open_items(id),
    doc_type     text not null,
    number       text not null,
    date         date not null,
    amount       numeric(18,2) not null check (amount <> 0),
    cancelled_at timestamptz
);
create index ix_adjustments_item on treasury.adjustments (open_item_id);
