-- Padrones de SUNAT cargados por la empresa (agentes de retención y percepción, buenos contribuyentes, exceptuados de percepción).
create table platform.tax_registry (
    kind  text not null check (kind in ('retention_agent', 'perception_agent', 'good_taxpayer', 'perception_exempt')),
    ruc   text not null check (ruc ~ '^[0-9]{11}$'),
    name  text,
    since date,
    primary key (kind, ruc)
);
create index ix_tax_registry_ruc on platform.tax_registry (ruc);
