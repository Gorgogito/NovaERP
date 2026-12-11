-- Reclasificación al cierre de los saldos a favor de clientes (saldo acreedor en cuentas por cobrar): un asiento a la fecha y su extorno al día siguiente.
create table treasury.reclassifications (
    id              uuid primary key,
    date            date not null unique,
    journal_number  text not null,
    reversal_number text not null,
    total           numeric(18,2) not null,
    created_by      uuid,
    created_at      timestamptz not null default now()
);
create trigger reclassifications_immutable before update or delete on treasury.reclassifications for each row execute function treasury.immutable();
