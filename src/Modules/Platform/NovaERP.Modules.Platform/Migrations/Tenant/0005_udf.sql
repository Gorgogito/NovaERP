-- Definiciones de campos definidos por el usuario (UDF). Los VALORES viven en una columna jsonb "udf"
-- de cada tabla de negocio (ver docs/adr/0008). Aquí solo se guardan los metadatos.
create table platform.udf_definitions (
    id          uuid primary key,
    entity      text    not null,                 -- p. ej. 'bp.partner', 'sales.invoice'
    key         text    not null,                 -- nombre técnico estable; no cambia ni se reutiliza
    label       text    not null,
    data_type   text    not null check (data_type in ('text','number','date','boolean','list')),
    required    boolean not null default false,
    options     jsonb,                            -- para 'list': arreglo de opciones permitidas
    is_searchable boolean not null default false, -- marca los campos que ameritan índice de expresión
    is_active   boolean not null default true,
    sort_order  int     not null default 0,
    created_at  timestamptz not null default now(),
    unique (entity, key)
);
