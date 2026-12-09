create schema if not exists control;

create table control.tenants (
    id            uuid primary key,
    slug          text        not null unique,
    name          text        not null,
    database_name text        not null unique,
    status        text        not null check (status in ('provisioning','active','failed','suspended')),
    created_at    timestamptz not null default now()
);
