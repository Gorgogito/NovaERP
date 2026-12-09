create schema if not exists platform;

-- Metadatos de la instancia del cliente (una fila).
create table platform.tenant_settings (
    id         boolean primary key default true check (id),
    created_at timestamptz not null default now()
);
insert into platform.tenant_settings default values;
