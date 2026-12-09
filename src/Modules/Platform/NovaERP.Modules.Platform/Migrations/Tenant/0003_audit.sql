create table platform.audit_log (
    id        bigint generated always as identity primary key,
    at        timestamptz not null default now(),
    user_id   uuid,                       -- sin FK: el registro sobrevive aunque se borre el usuario
    username  text,
    action    text        not null,       -- p. ej. user.create, auth.login_failed
    entity    text,
    entity_id text,
    detail    jsonb,                      -- nunca contiene secretos (contraseñas, tokens)
    ip        text
);
create index ix_audit_at on platform.audit_log (at desc);
create index ix_audit_user on platform.audit_log (user_id, id desc);
create index ix_audit_entity on platform.audit_log (entity, entity_id, id desc);

-- Registro de solo-añadir: ninguna modificación ni borrado, ni siquiera desde la aplicación.
create function platform.audit_log_immutable() returns trigger language plpgsql as $$
begin
    raise exception 'audit_log es de solo añadir (% no permitido)', tg_op using errcode = '42501';
end $$;

create trigger audit_log_no_update before update or delete on platform.audit_log
    for each row execute function platform.audit_log_immutable();
create trigger audit_log_no_truncate before truncate on platform.audit_log
    for each statement execute function platform.audit_log_immutable();
