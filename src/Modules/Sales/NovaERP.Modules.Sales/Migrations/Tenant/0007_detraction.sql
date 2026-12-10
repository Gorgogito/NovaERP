alter table sales.invoices add column detraction_code text, add column detraction_percent numeric(6,2), add column detraction_amount numeric(18,2) not null default 0;
