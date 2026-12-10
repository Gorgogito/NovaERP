-- Saldos iniciales: deudas por documento y saldo de caja y bancos al empezar a usar el sistema.
create table treasury.openings (
    id               uuid primary key,
    date             date not null,
    account_id       uuid references treasury.accounts(id),          -- saldo de caja o banco
    source_id        uuid unique references treasury.open_items(source_id), -- o un documento por cobrar / por pagar
    amount           numeric(18,2) not null check (amount <> 0),
    journal_entry_id uuid not null,
    journal_number   text not null,
    reversed_at      timestamptz,
    created_by       uuid,
    created_at       timestamptz not null default now(),
    check ((account_id is null) <> (source_id is null))
);
create unique index ux_openings_account on treasury.openings (account_id) where reversed_at is null;

create function treasury.guard_opening() returns trigger language plpgsql as $$
begin
    if tg_op <> 'UPDATE' or (to_jsonb(new) - 'reversed_at') is distinct from (to_jsonb(old) - 'reversed_at') or old.reversed_at is not null then
        raise exception 'Un saldo inicial solo se puede anular' using errcode = '42501';
    end if;
    return new;
end $$;
create trigger openings_guard before update or delete on treasury.openings for each row execute function treasury.guard_opening();
