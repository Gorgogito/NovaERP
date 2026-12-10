-- Cuentas de caja y bancos, cobros y pagos.
create table treasury.accounts (
    id           uuid primary key,
    code         text not null unique,
    name         text not null,
    kind         text not null check (kind in ('cash', 'bank')),
    ledger_code  text not null,                 -- cuenta contable (101, 104…)
    bank_name    text,
    bank_account text,
    is_active    boolean not null default true
);

create table treasury.payments (
    id               uuid primary key,
    number           text not null unique,
    kind             text not null check (kind in ('receivable', 'payable')),   -- qué saldo cancela
    flow             text not null check (flow in ('in', 'out')),               -- dinero que entra o sale
    date             date not null,
    partner_id       uuid not null,
    partner_name     text not null,
    account_id       uuid not null references treasury.accounts(id),
    method           text not null check (method in ('cash', 'transfer', 'check', 'card', 'other')),
    reference        text,
    amount           numeric(18,2) not null check (amount > 0),
    journal_entry_id uuid not null,
    journal_number   text not null,
    reconciled_on    date,
    reversed_at      timestamptz,
    reversal_reason  text,
    created_by       uuid,
    created_at       timestamptz not null default now()
);
create index ix_payments_account on treasury.payments (account_id, date);

create table treasury.applications (
    payment_id   uuid not null references treasury.payments(id),
    open_item_id uuid not null references treasury.open_items(id),
    amount       numeric(18,2) not null check (amount <> 0),   -- con el signo del saldo que cancela
    primary key (payment_id, open_item_id)
);
create index ix_applications_item on treasury.applications (open_item_id);

-- Un pago registrado solo admite conciliarse o revertirse (una vez).
create function treasury.guard_payment() returns trigger language plpgsql as $$
begin
    if tg_op <> 'UPDATE'
       or (to_jsonb(new) - 'reversed_at' - 'reversal_reason' - 'reconciled_on') is distinct from (to_jsonb(old) - 'reversed_at' - 'reversal_reason' - 'reconciled_on')
       or (old.reversed_at is not null) then
        raise exception 'Los cobros y pagos registrados solo se pueden conciliar o revertir' using errcode = '42501';
    end if;
    return new;
end $$;
create function treasury.immutable() returns trigger language plpgsql as $$
begin
    raise exception 'Registro de solo añadir' using errcode = '42501';
end $$;
create trigger payments_guard before update or delete on treasury.payments for each row execute function treasury.guard_payment();
create trigger applications_immutable before update or delete on treasury.applications for each row execute function treasury.immutable();
create trigger payments_no_truncate before truncate on treasury.payments for each statement execute function treasury.immutable();

-- Saldo de cada documento: importe + ajustes − cobros/pagos vigentes.
create view treasury.balances as
select o.id, o.source_id, o.kind, o.partner_id, o.partner_name, o.doc_type, o.number, o.issue_date, o.due_date, o.amount, o.account_code, o.on_hold,
       coalesce(a.total, 0) as adjusted,
       coalesce(p.total, 0) as applied,
       o.amount + coalesce(a.total, 0) - coalesce(p.total, 0) as balance
from treasury.open_items o
left join lateral (select sum(x.amount) total from treasury.adjustments x where x.open_item_id = o.id and x.cancelled_at is null) a on true
left join lateral (select sum(x.amount) total from treasury.applications x join treasury.payments h on h.id = x.payment_id
                   where x.open_item_id = o.id and h.reversed_at is null) p on true
where o.cancelled_at is null;
