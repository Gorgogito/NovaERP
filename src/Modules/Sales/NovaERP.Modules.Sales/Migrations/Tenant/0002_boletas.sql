-- La misma tabla guarda facturas (01) y boletas (03).
alter table sales.invoices add column doc_type_code text not null default '01' check (doc_type_code in ('01', '03'));
