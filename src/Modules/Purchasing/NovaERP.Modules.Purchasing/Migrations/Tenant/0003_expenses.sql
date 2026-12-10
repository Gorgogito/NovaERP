-- Gastos sin orden de compra: facturas de servicios, boletas, tickets y recibos por honorarios.
create table purchasing.expenses (
    id               uuid primary key,
    partner_id       uuid not null,
    partner_name     text not null,
    partner_doc_type text not null,
    partner_doc_number text,
    doc_type_code    text not null check (doc_type_code in ('01', '02', '03', '12', '14')),
    series           text not null,
    doc_number       bigint not null check (doc_number > 0),
    issue_date       date not null,
    due_date         date not null,
    posting_date     date not null,
    account_code     text not null,
    description      text not null,
    base             numeric(18,2) not null check (base > 0),
    taxed            boolean not null,
    igv              numeric(18,2) not null,
    total            numeric(18,2) not null,
    withholding_rate numeric(6,4)  not null default 0,
    withholding      numeric(18,2) not null default 0,
    journal_entry_id uuid not null,
    journal_number   text not null,
    reversed_at      timestamptz,
    reversal_reason  text,
    created_by       uuid,
    created_at       timestamptz not null default now(),
    check (total = base + igv),
    check (due_date >= issue_date)
);
create unique index ux_expense_doc on purchasing.expenses (partner_id, doc_type_code, series, doc_number) where reversed_at is null;

create trigger expenses_guard before update or delete on purchasing.expenses for each row execute function purchasing.only_reversal();
create trigger expenses_no_truncate before truncate on purchasing.expenses for each statement execute function purchasing.immutable();
