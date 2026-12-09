create schema if not exists masterdata;

create table masterdata.uoms (
    code      text primary key check (code ~ '^[A-Z0-9]{1,5}$'),
    name      text    not null,
    is_active boolean not null default true
);
-- Códigos de unidad de medida (UN/ECE Rec. 20, y ZZ para servicios según SUNAT).
insert into masterdata.uoms(code, name) values
    ('NIU', 'Unidad'), ('ZZ', 'Servicio'), ('KGM', 'Kilogramo'), ('LTR', 'Litro'), ('MTR', 'Metro'), ('BX', 'Caja');

create table masterdata.partners (
    id                 uuid primary key,
    code               text not null unique,
    is_customer        boolean not null,
    is_supplier        boolean not null,
    doc_type           text not null check (doc_type in ('0', '1', '4', '6', '7', 'A')),
    doc_number         text,
    legal_name         text not null check (length(btrim(legal_name)) > 0),
    trade_name         text,
    email              text,
    phone              text,
    address            text,
    payment_terms_days int not null default 0 check (payment_terms_days between 0 and 365),
    credit_limit       numeric(18,2) not null default 0 check (credit_limit >= 0),
    currency_code      text not null default 'PEN',
    udf                jsonb not null default '{}',
    is_active          boolean not null default true,
    created_at         timestamptz not null default now(),
    check (is_customer or is_supplier),
    check ((doc_type = '0' and doc_number is null) or (doc_type <> '0' and doc_number is not null))
);
create unique index ux_partners_doc on masterdata.partners (doc_type, doc_number) where doc_type <> '0';
create index ix_partners_name on masterdata.partners (lower(legal_name));

create table masterdata.partner_contacts (
    id         uuid primary key,
    partner_id uuid not null references masterdata.partners(id) on delete cascade,
    name       text not null,
    role       text,
    email      text,
    phone      text
);
create index ix_partner_contacts_partner on masterdata.partner_contacts (partner_id);

create table masterdata.items (
    id              uuid primary key,
    code            text not null unique check (code ~ '^[A-Z0-9][A-Z0-9._-]{0,29}$'),
    name            text not null check (length(btrim(name)) > 0),
    kind            text not null check (kind in ('inventory', 'service', 'non_inventory')),
    uom_code        text not null references masterdata.uoms(code),
    is_sold         boolean not null default true,
    is_purchased    boolean not null default true,
    tax_affectation text not null check (tax_affectation in ('taxed', 'exempt', 'unaffected')),
    list_price      numeric(18,4) not null default 0 check (list_price >= 0),
    currency_code   text not null default 'PEN',
    udf             jsonb not null default '{}',
    is_active       boolean not null default true,
    created_at      timestamptz not null default now(),
    check (is_sold or is_purchased)
);
create index ix_items_name on masterdata.items (lower(name));
