-- Anticipos de clientes: un pedido confirmado puede tener varios comprobantes de anticipo antes de su factura final.
alter table sales.invoices add column is_advance boolean not null default false;
alter table sales.invoices add column advance_total numeric(18,2) not null default 0;   -- anticipos descontados en la factura final (con IGV)

create table sales.advance_applications (
    invoice_id          uuid not null references sales.invoices(id),   -- factura final
    advance_invoice_id  uuid not null references sales.invoices(id),
    affectation         text not null check (affectation in ('taxed', 'exempt', 'unaffected')),
    base_amount         numeric(18,2) not null check (base_amount > 0),
    igv                 numeric(18,2) not null,
    total               numeric(18,2) not null check (total > 0),
    primary key (invoice_id, advance_invoice_id)
);
create trigger advance_applications_immutable before update or delete on sales.advance_applications for each row execute function sales.immutable();
create trigger advance_applications_no_truncate before truncate on sales.advance_applications for each statement execute function sales.immutable();

-- La regla de un solo comprobante vigente por pedido no cuenta los anticipos.
create or replace function sales.one_live_invoice() returns trigger language plpgsql as $$
begin
    if not new.is_advance and exists (select 1 from sales.invoices i where i.order_id = new.order_id and not i.is_advance
               and not exists (select 1 from sales.voidings v where v.source_id = i.id)) then
        raise exception 'El pedido ya tiene un comprobante vigente' using errcode = '23505';
    end if;
    return new;
end $$;
