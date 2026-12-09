create schema if not exists accounting;

-- Plan de cuentas. 'is_posting' = admite asientos (cuentas de detalle); las demás solo agrupan.
create table accounting.accounts (
    code       text primary key check (code ~ '^[0-9]{2,12}$'),
    name       text    not null,
    nature     text    not null check (nature in ('debit', 'credit')),
    is_posting boolean not null,
    is_active  boolean not null default true,
    created_at timestamptz not null default now()
);

create table accounting.periods (
    year      int  not null check (year between 2000 and 2100),
    month     int  not null check (month between 1 and 12),
    status    text not null default 'open' check (status in ('open', 'closed')),
    closed_at timestamptz,
    closed_by uuid,
    primary key (year, month)
);

create table accounting.journal_entries (
    id          uuid primary key,
    number      text not null unique,
    entry_date  date not null,
    year        int  not null,
    month       int  not null,
    description text not null check (length(btrim(description)) > 0),
    source_type text not null default 'manual',
    source_ref  text,
    reverses_id uuid unique references accounting.journal_entries(id),
    created_by  uuid,
    created_at  timestamptz not null default now(),
    foreign key (year, month) references accounting.periods(year, month),
    check (extract(year from entry_date) = year and extract(month from entry_date) = month)
);
create index ix_journal_entries_date on accounting.journal_entries (entry_date, number);

create table accounting.journal_lines (
    entry_id        uuid not null references accounting.journal_entries(id),
    line_no         int  not null,
    account_code    text not null references accounting.accounts(code),
    debit           numeric(18,2) not null default 0 check (debit  >= 0),
    credit          numeric(18,2) not null default 0 check (credit >= 0),
    description     text,
    foreign_currency text,
    foreign_amount  numeric(18,2),
    primary key (entry_id, line_no),
    check ((debit > 0) <> (credit > 0))          -- cada línea afecta UN solo lado
);
create index ix_journal_lines_account on accounting.journal_lines (account_code);

-- Los asientos registrados NO se modifican ni se borran: se corrigen con un contra-asiento.
create function accounting.immutable() returns trigger language plpgsql as $$
begin
    raise exception 'Los asientos son de solo añadir: use un contra-asiento para corregir' using errcode = '42501';
end $$;
create trigger journal_entries_immutable before update or delete on accounting.journal_entries for each row execute function accounting.immutable();
create trigger journal_lines_immutable    before update or delete on accounting.journal_lines   for each row execute function accounting.immutable();
create trigger journal_entries_no_truncate before truncate on accounting.journal_entries for each statement execute function accounting.immutable();
create trigger journal_lines_no_truncate   before truncate on accounting.journal_lines   for each statement execute function accounting.immutable();

-- Respaldo en la base: no se registra en un periodo cerrado.
create function accounting.check_period_open() returns trigger language plpgsql as $$
begin
    if (select status from accounting.periods where year = new.year and month = new.month) <> 'open' then
        raise exception 'El periodo %-% está cerrado', new.year, new.month using errcode = '23514';
    end if;
    return new;
end $$;
create trigger journal_entries_period_open before insert on accounting.journal_entries for each row execute function accounting.check_period_open();

-- Respaldo en la base: partida doble. Se evalúa al confirmar la transacción.
create function accounting.check_balanced() returns trigger language plpgsql as $$
declare d numeric; c numeric; n int;
begin
    select coalesce(sum(debit), 0), coalesce(sum(credit), 0), count(*) into d, c, n from accounting.journal_lines where entry_id = new.entry_id;
    if d <> c or n < 2 then
        raise exception 'El asiento % no cuadra o tiene menos de 2 líneas (debe=%, haber=%)', new.entry_id, d, c using errcode = '23514';
    end if;
    return null;
end $$;
create constraint trigger journal_lines_balanced after insert on accounting.journal_lines
    deferrable initially deferred for each row execute function accounting.check_balanced();
