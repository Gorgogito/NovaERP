-- Un comprobante rechazado se revierte (queda registrado en sales.voidings) y su pedido puede volver a facturarse con otro número.
alter table sales.invoices drop constraint invoices_order_id_key;
create index ix_invoices_order on sales.invoices (order_id);

-- Se mantiene la regla: un pedido tiene como máximo un comprobante sin revertir.
create function sales.one_live_invoice() returns trigger language plpgsql as $$
begin
    if exists (select 1 from sales.invoices i where i.order_id = new.order_id
               and not exists (select 1 from sales.voidings v where v.source_id = i.id)) then
        raise exception 'El pedido ya tiene un comprobante vigente' using errcode = '23505';
    end if;
    return new;
end $$;
create trigger invoices_one_live before insert on sales.invoices for each row execute function sales.one_live_invoice();
