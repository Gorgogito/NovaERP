create schema if not exists crm;

create table crm.stages (
    code        text primary key,
    name        text not null,
    position    int  not null unique,
    probability int  not null check (probability between 0 and 100),
    is_won      boolean not null default false,
    is_lost     boolean not null default false,
    check (not (is_won and is_lost))
);
insert into crm.stages(code, name, position, probability, is_won, is_lost) values
    ('new',         'Nuevo',        10,  10, false, false),
    ('qualified',   'Calificado',   20,  30, false, false),
    ('proposal',    'Propuesta',    30,  60, false, false),
    ('negotiation', 'Negociación',  40,  80, false, false),
    ('won',         'Ganada',       90, 100, true,  false),
    ('lost',        'Perdida',      99,   0, false, true);

create table crm.opportunities (
    id            uuid primary key,
    number        text not null unique,
    title         text not null check (length(btrim(title)) > 0),
    partner_id    uuid,                                   -- socio de datos maestros (sin FK: otro módulo)
    prospect_name text,
    contact_name  text,
    contact_email text,
    contact_phone text,
    stage_code    text not null references crm.stages(code),
    amount        numeric(18,2) not null default 0 check (amount >= 0),
    currency_code text not null default 'PEN',
    expected_close date,
    owner_user_id uuid,
    source        text,
    notes         text,
    lost_reason   text,
    created_at    timestamptz not null default now(),
    closed_at     timestamptz,
    check (partner_id is not null or length(btrim(coalesce(prospect_name, ''))) > 0)
);
create index ix_opportunities_stage on crm.opportunities (stage_code);

create table crm.opportunity_history (
    id             bigint generated always as identity primary key,
    opportunity_id uuid not null references crm.opportunities(id),
    from_stage     text,
    to_stage       text not null,
    username       text,
    at             timestamptz not null default now(),
    note           text
);

create table crm.activities (
    id             uuid primary key,
    opportunity_id uuid not null references crm.opportunities(id),
    kind           text not null check (kind in ('call', 'meeting', 'email', 'task')),
    subject        text not null check (length(btrim(subject)) > 0),
    due_at         timestamptz,
    done_at        timestamptz,
    notes          text,
    created_at     timestamptz not null default now()
);
create index ix_activities_opportunity on crm.activities (opportunity_id);
