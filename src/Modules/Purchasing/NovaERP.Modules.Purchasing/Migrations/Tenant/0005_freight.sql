-- Flete y otros costos vinculados: el gasto ajusta el valor del stock de las recepciones que transportó.
alter table purchasing.expenses add column inventory_movement_id uuid;
alter table purchasing.expenses add column inventory_number text;

create table purchasing.freight_allocations (
    expense_id uuid not null references purchasing.expenses(id),
    receipt_id uuid not null references purchasing.receipts(id),
    amount     numeric(18,2) not null,
    primary key (expense_id, receipt_id)
);
create trigger freight_immutable before update or delete on purchasing.freight_allocations for each row execute function purchasing.immutable();
