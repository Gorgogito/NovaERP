-- Extracto bancario: cada línea se casa con un cobro o pago (lo concilia) o se descarta con un motivo.
create table treasury.statement_lines (
    id               uuid primary key,
    account_id       uuid not null references treasury.accounts(id),
    date             date not null,
    description      text not null,
    reference        text,
    amount           numeric(18,2) not null check (amount <> 0),   -- positivo entra, negativo sale
    payment_id       uuid references treasury.payments(id),
    dismissed_reason text,
    imported_at      timestamptz not null default now(),
    imported_by      uuid,
    position         int not null,
    check (payment_id is null or dismissed_reason is null)
);
create index ix_statement_lines_account on treasury.statement_lines (account_id, date);
create unique index ux_statement_lines_payment on treasury.statement_lines (payment_id) where payment_id is not null;
