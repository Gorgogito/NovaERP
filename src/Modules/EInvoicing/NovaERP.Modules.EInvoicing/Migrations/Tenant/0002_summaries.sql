-- Boletas (y sus notas) se informan en el resumen diario; los envíos agrupados se procesan con ticket.
alter table einvoicing.documents rename column invoice_id to source_id;
alter table einvoicing.documents add column delivery text not null default 'direct' check (delivery in ('direct', 'summary'));
alter table einvoicing.documents add column issue_date date;
alter table einvoicing.documents add column summary_data jsonb;

create or replace function einvoicing.guard_documents() returns trigger language plpgsql as $$
begin
    if tg_op in ('DELETE', 'TRUNCATE') then raise exception 'Los comprobantes electrónicos no se borran' using errcode = '42501'; end if;
    if new.source_id <> old.source_id or new.doc_type_code <> old.doc_type_code or new.series <> old.series or new.number <> old.number
       or new.xml_unsigned <> old.xml_unsigned or new.created_at <> old.created_at or new.delivery <> old.delivery
       or new.issue_date is distinct from old.issue_date or new.summary_data is distinct from old.summary_data then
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

create table einvoicing.batches (
    id                   uuid primary key,
    kind                 text not null check (kind in ('summary', 'voided')),
    issue_date           date not null,                 -- fecha de generación (parte del identificador)
    seq                  int  not null check (seq >= 1),
    reference_date       date not null,                 -- fecha de emisión de los comprobantes informados
    status               text not null check (status in ('pending', 'sent', 'accepted', 'rejected', 'send_error')),
    xml_unsigned         bytea not null,
    xml_signed           bytea,
    ticket               text,
    cdr                  bytea,
    response_code        text,
    response_description text,
    environment          text,
    attempts             int not null default 0,
    last_attempt_at      timestamptz,
    last_error           text,
    sending_since        timestamptz,
    created_by           uuid,
    created_at           timestamptz not null default now(),
    unique (kind, issue_date, seq)
);

create table einvoicing.batch_items (
    batch_id    uuid not null references einvoicing.batches(id),
    line_no     int  not null,
    document_id uuid not null references einvoicing.documents(id),
    condition   int  not null check (condition in (1, 3)),     -- catálogo 19: 1 adicionar, 3 anulado
    reason      text,
    primary key (batch_id, line_no),
    unique (batch_id, document_id)
);
create index ix_batch_items_document on einvoicing.batch_items (document_id);

create function einvoicing.guard_batches() returns trigger language plpgsql as $$
begin
    if tg_op in ('DELETE', 'TRUNCATE') then raise exception 'Los envíos agrupados no se borran' using errcode = '42501'; end if;
    if new.kind <> old.kind or new.issue_date <> old.issue_date or new.seq <> old.seq or new.reference_date <> old.reference_date
       or new.xml_unsigned <> old.xml_unsigned or (old.xml_signed is not null and new.xml_signed is distinct from old.xml_signed) then
        raise exception 'El envío generado no se modifica' using errcode = '42501';
    end if;
    if old.status in ('accepted', 'rejected') and new.status <> old.status then
        raise exception 'Un envío aceptado o rechazado no cambia de estado' using errcode = '42501';
    end if;
    return new;
end $$;
create trigger batches_guard before update or delete on einvoicing.batches for each row execute function einvoicing.guard_batches();
create trigger batches_no_truncate before truncate on einvoicing.batches for each statement execute function einvoicing.guard_batches();

create function einvoicing.immutable_items() returns trigger language plpgsql as $$
begin
    raise exception 'Las líneas de un envío no se modifican' using errcode = '42501';
end $$;
create trigger batch_items_immutable before update or delete on einvoicing.batch_items for each row execute function einvoicing.immutable_items();
create trigger batch_items_no_truncate before truncate on einvoicing.batch_items for each statement execute function einvoicing.immutable_items();
