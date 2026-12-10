alter table purchasing.invoices add column detraction_code text, add column detraction_amount numeric(18,2) not null default 0;
alter table purchasing.expenses add column detraction_code text, add column detraction_amount numeric(18,2) not null default 0;
