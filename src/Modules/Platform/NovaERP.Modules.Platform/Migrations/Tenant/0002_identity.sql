create table platform.roles (
    id         uuid primary key,
    code       text        not null,
    name       text        not null,
    is_system  boolean     not null default false,  -- rol de sistema: no se puede borrar ni renombrar su código
    is_admin   boolean     not null default false,  -- concede TODOS los permisos del catálogo, presentes y futuros
    created_at timestamptz not null default now()
);
create unique index ux_roles_code on platform.roles (lower(code));

create table platform.role_permissions (
    role_id    uuid not null references platform.roles(id) on delete cascade,
    permission text not null,
    primary key (role_id, permission)
);

create table platform.users (
    id                  uuid primary key,
    username            text        not null,
    display_name        text        not null,
    email               text,
    password_hash       text        not null,
    is_active           boolean     not null default true,
    failed_attempts     int         not null default 0,
    locked_until        timestamptz,
    must_change_password boolean    not null default false,
    created_at          timestamptz not null default now(),
    updated_at          timestamptz not null default now()
);
create unique index ux_users_username on platform.users (lower(username));

create table platform.user_roles (
    user_id uuid not null references platform.users(id) on delete cascade,
    role_id uuid not null references platform.roles(id) on delete cascade,
    primary key (user_id, role_id)
);

create table platform.refresh_tokens (
    id          uuid primary key,
    user_id     uuid        not null references platform.users(id) on delete cascade,
    token_hash  text        not null unique,   -- SHA-256 del token; el token en claro nunca se guarda
    created_at  timestamptz not null default now(),
    expires_at  timestamptz not null,
    revoked_at  timestamptz,
    replaced_by uuid
);
create index ix_refresh_tokens_user on platform.refresh_tokens (user_id);
