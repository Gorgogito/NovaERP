-- Anticipos a proveedores: comprobante del anticipo (sin líneas) y su aplicación en las facturas posteriores de la orden.
alter table purchasing.invoices add column is_advance boolean not null default false;
alter table purchasing.invoices add column advance_total numeric(18,2) not null default 0;   -- anticipos descontados (con IGV)

create table purchasing.advance_applications (
    invoice_id          uuid not null references purchasing.invoices(id),
    advance_invoice_id  uuid not null references purchasing.invoices(id),
    primary key (invoice_id, advance_invoice_id)
);
create trigger advance_applications_immutable before update or delete on purchasing.advance_applications for each row execute function purchasing.immutable();
create trigger advance_applications_no_truncate before truncate on purchasing.advance_applications for each statement execute function purchasing.immutable();
