-- Importaciones (DAM). Cada una crea su recepción y la factura del exterior; los tributos quedan por pagar al agente de aduana o a SUNAT.
create table purchasing.imports (
    id                  uuid primary key,
    order_id            uuid not null references purchasing.orders(id),
    receipt_id          uuid not null references purchasing.receipts(id),
    invoice_id          uuid not null references purchasing.invoices(id),
    customs_code        text not null,              -- aduana (tabla 11)
    dam_number          bigint not null check (dam_number > 0),
    date                date not null,
    customs_partner_id  uuid not null,
    customs_partner_name text not null,
    supplier_name       text not null,
    currency_code       text not null,
    exchange_rate       numeric(12,6) not null check (exchange_rate > 0),
    fob                 numeric(18,2) not null,     -- moneda del proveedor
    freight_insurance   numeric(18,2) not null,     -- moneda del proveedor
    duties              numeric(18,2) not null,     -- soles
    igv                 numeric(18,2) not null,     -- soles
    perception          numeric(18,2) not null,     -- soles
    customs_value       numeric(18,2) not null,     -- soles: base del IGV
    landed_cost         numeric(18,2) not null,     -- soles: lo que ingresa al kardex
    journal_number      text not null,
    reversed_at         timestamptz,
    reversal_reason     text,
    created_by          uuid,
    created_at          timestamptz not null default now()
);
create unique index ux_import_dam on purchasing.imports (customs_code, (extract(year from date)), dam_number) where reversed_at is null;
create trigger imports_guard before update or delete on purchasing.imports for each row execute function purchasing.only_reversal();
create trigger imports_no_truncate before truncate on purchasing.imports for each statement execute function purchasing.immutable();
