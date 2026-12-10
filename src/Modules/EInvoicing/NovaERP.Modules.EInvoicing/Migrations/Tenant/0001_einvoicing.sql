create schema if not exists einvoicing;

-- Datos del emisor (una sola fila).
create table einvoicing.issuer (
    id         int primary key check (id = 1),
    ruc        text not null check (ruc ~ '^[0-9]{11}$'),
    legal_name text not null check (length(btrim(legal_name)) > 0),
    trade_name text,
    address    text,
    updated_at timestamptz not null default now()
);

create table einvoicing.documents (
    id                   uuid primary key,
    invoice_id           uuid not null unique,          -- sin FK entre esquemas de módulos
    doc_type_code        text not null check (doc_type_code in ('01', '03', '07', '08')),
    series               text not null,
    number               bigint not null check (number >= 1),
    xml_unsigned         bytea not null,
    xml_signed           bytea,
    status               text not null check (status in ('pending', 'accepted', 'rejected', 'send_error')),
    cdr                  bytea,
    response_code        text,
    response_description text,
    environment          text,
    attempts             int not null default 0,
    last_attempt_at      timestamptz,
    last_error           text,
    sending_since        timestamptz,                   -- reserva para que dos envíos no choquen
    created_at           timestamptz not null default now(),
    accepted_at          timestamptz,
    unique (doc_type_code, series, number)
);
create index ix_documents_status on einvoicing.documents (status);

-- El comprobante generado no se altera: solo cambian el estado y los resultados del envío; el XML firmado se fija una vez.
create function einvoicing.guard_documents() returns trigger language plpgsql as $$
begin
    if tg_op in ('DELETE', 'TRUNCATE') then raise exception 'Los comprobantes electrónicos no se borran' using errcode = '42501'; end if;
    if new.invoice_id <> old.invoice_id or new.doc_type_code <> old.doc_type_code or new.series <> old.series or new.number <> old.number
       or new.xml_unsigned <> old.xml_unsigned or new.created_at <> old.created_at then
        raise exception 'El comprobante electrónico generado no se modifica' using errcode = '42501';
    end if;
    if old.xml_signed is not null and new.xml_signed is distinct from old.xml_signed then
        raise exception 'El XML firmado no se modifica' using errcode = '42501';
    end if;
    if old.status in ('accepted', 'rejected') and new.status <> old.status then
        raise exception 'Un comprobante aceptado o rechazado no cambia de estado' using errcode = '42501';
    end if;
    return new;
end $$;
create trigger documents_guard before update or delete on einvoicing.documents for each row execute function einvoicing.guard_documents();
create trigger documents_no_truncate before truncate on einvoicing.documents for each statement execute function einvoicing.guard_documents();
