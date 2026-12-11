-- Moneda extranjera: saldos y cuentas en su moneda; local_amount = soles que se dan de baja del saldo (al tipo de cambio de origen).
alter table treasury.accounts add column currency_code text not null default 'PEN';
alter table treasury.open_items add column currency_code text not null default 'PEN';
alter table treasury.open_items add column exchange_rate numeric(12,6) not null default 1 check (exchange_rate > 0);
alter table treasury.payments add column currency_code text not null default 'PEN';
alter table treasury.payments add column exchange_rate numeric(12,6) not null default 1 check (exchange_rate > 0);
alter table treasury.applications add column local_amount numeric(18,2);     -- nulo = igual a amount

create or replace view treasury.balances as
select o.id, o.source_id, o.kind, o.partner_id, o.partner_name, o.doc_type, o.number, o.issue_date, o.due_date, o.amount, o.account_code, o.on_hold,
       coalesce(a.total, 0) as adjusted,
       coalesce(p.total, 0) as applied,
       o.amount + coalesce(a.total, 0) - coalesce(p.total, 0) as balance,
       o.currency_code, o.exchange_rate,
       round(o.amount * o.exchange_rate, 2) + coalesce(a.local, 0) - coalesce(p.local, 0) as local_balance
from treasury.open_items o
left join lateral (select sum(x.amount) total, sum(round(x.amount * o.exchange_rate, 2)) local from treasury.adjustments x where x.open_item_id = o.id and x.cancelled_at is null) a on true
left join lateral (select sum(x.amount) total, sum(coalesce(x.local_amount, x.amount)) local from treasury.applications x join treasury.payments h on h.id = x.payment_id
                   where x.open_item_id = o.id and h.reversed_at is null) p on true
where o.cancelled_at is null;

-- Ajustes por diferencia de cambio al cierre: un asiento a la fecha y su extorno al día siguiente.
create table treasury.revaluations (
    id              uuid primary key,
    date            date not null unique,
    journal_number  text not null,
    reversal_number text not null,
    gain            numeric(18,2) not null,
    loss            numeric(18,2) not null,
    created_by      uuid,
    created_at      timestamptz not null default now()
);
create trigger revaluations_immutable before update or delete on treasury.revaluations for each row execute function treasury.immutable();
