-- Monedas. Exactamente una es la moneda local (la contable).
create table platform.currencies (
    code      text primary key check (code ~ '^[A-Z]{3}$'),
    name      text    not null,
    symbol    text    not null,
    decimals  int     not null default 2 check (decimals between 0 and 6),
    is_local  boolean not null default false,
    is_active boolean not null default true
);
create unique index ux_currencies_single_local on platform.currencies (is_local) where is_local;

insert into platform.currencies (code, name, symbol, decimals, is_local) values
    ('PEN', 'Sol', 'S/', 2, true),
    ('USD', 'Dólar estadounidense', 'US$', 2, false);

-- Tipo de cambio diario: unidades de moneda LOCAL por 1 unidad de la moneda extranjera.
create table platform.exchange_rates (
    currency_code text    not null references platform.currencies(code),
    rate_date     date    not null,
    buy           numeric(18,8) not null check (buy  > 0),
    sell          numeric(18,8) not null check (sell > 0),
    source        text    not null,                 -- 'manual', 'sunat', ...
    created_at    timestamptz not null default now(),
    primary key (currency_code, rate_date)
);

-- Series de numeración (p. ej. F001 para facturas). Sin saltos: se consume dentro de la transacción del documento.
create table platform.number_series (
    id            uuid primary key,
    document_type text   not null,                  -- p. ej. 'sales.invoice'
    code          text   not null,                  -- p. ej. 'F001'
    next_number   bigint not null default 1 check (next_number >= 1),
    padding       int    not null default 8 check (padding between 1 and 12),
    is_active     boolean not null default true,
    created_at    timestamptz not null default now(),
    unique (document_type, code)
);

-- Parámetros con vigencia. Cada valor exige su FUENTE (norma, resolución, decisión interna) y es inmutable:
-- una corrección es una fila nueva con la fecha de vigencia que corresponda.
create table platform.parameters (
    key         text not null,
    valid_from  date not null,
    value       text not null,
    source      text not null check (length(btrim(source)) >= 3),
    created_by  uuid,
    created_at  timestamptz not null default now(),
    primary key (key, valid_from)
);

create function platform.parameters_immutable() returns trigger language plpgsql as $$
begin
    raise exception 'parameters es de solo añadir: registre una vigencia nueva en lugar de modificar' using errcode = '42501';
end $$;
create trigger parameters_no_change before update or delete on platform.parameters
    for each row execute function platform.parameters_immutable();
