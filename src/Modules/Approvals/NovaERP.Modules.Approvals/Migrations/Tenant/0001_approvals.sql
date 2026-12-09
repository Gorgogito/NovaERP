create schema if not exists approvals;

create table approvals.templates (
    id            uuid primary key,
    document_type text not null,
    name          text not null check (length(btrim(name)) > 0),
    is_active     boolean not null default true,
    amount_min    numeric(18,2),
    amount_max    numeric(18,2),
    discount_min  numeric(5,2),
    created_at    timestamptz not null default now(),
    check (amount_min is null or amount_min >= 0),
    check (amount_max is null or amount_min is null or amount_max > amount_min),
    check (discount_min is null or discount_min between 0 and 100)
);

-- approvers: 'user:<uuid>' o 'role:<código>'
create table approvals.template_stages (
    template_id uuid not null references approvals.templates(id) on delete cascade,
    stage_no    int  not null check (stage_no >= 1),
    approvers   text[] not null check (cardinality(approvers) >= 1),
    required    int  not null check (required >= 1),
    primary key (template_id, stage_no)
);

create table approvals.requests (
    id             uuid primary key,
    document_type  text not null,
    document_id    uuid not null,
    document_number text not null,
    requested_by   uuid,
    requested_by_name text,
    facts          jsonb not null,
    facts_hash     text  not null,
    snapshot       jsonb,
    status         text  not null check (status in ('pending', 'approved', 'rejected', 'cancelled')),
    created_at     timestamptz not null default now(),
    decided_at     timestamptz
);
create unique index ux_requests_one_pending on approvals.requests (document_type, document_id) where status = 'pending';
create index ix_requests_doc on approvals.requests (document_type, document_id, created_at desc);

-- Etapas congeladas al crear la solicitud (cambiar la plantilla después no altera solicitudes en curso).
create table approvals.request_stages (
    request_id    uuid not null references approvals.requests(id) on delete cascade,
    seq           int  not null,
    template_name text not null,
    approvers     text[] not null,
    required      int  not null,
    primary key (request_id, seq)
);

create table approvals.decisions (
    id         bigint generated always as identity primary key,
    request_id uuid not null references approvals.requests(id) on delete cascade,
    seq        int  not null,
    user_id    uuid not null,
    username   text not null,
    decision   text not null check (decision in ('approve', 'reject')),
    comment    text,
    at         timestamptz not null default now(),
    unique (request_id, seq, user_id)
);
