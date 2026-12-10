-- Anulación de comprobantes aceptados: se informa por comunicación de baja (facturas) o resumen diario (boletas).
alter table einvoicing.documents add column voided_at timestamptz;

create function einvoicing.guard_voided() returns trigger language plpgsql as $$
begin
    if old.voided_at is not null and new.voided_at is distinct from old.voided_at then
        raise exception 'Una anulación no se deshace' using errcode = '42501';
    end if;
    if new.voided_at is not null and new.status <> 'accepted' then
        raise exception 'Solo se anula un comprobante aceptado' using errcode = '42501';
    end if;
    return new;
end $$;
create trigger documents_guard_voided before update on einvoicing.documents for each row execute function einvoicing.guard_voided();
