create schema if not exists books;

-- Archivos generados. Lo presentado a SUNAT se conserva tal cual, con su constancia.
create table books.files (
    id           uuid primary key,
    book         text not null check (book in ('5.1', '5.3', '6.1', 'rvie', 'rce')),
    year         int  not null check (year between 2000 and 2100),
    month        int  not null check (month between 1 and 12),
    file_name    text not null,
    sha256       text not null,
    content      bytea not null,
    row_count    int  not null,
    created_by   uuid,
    created_at   timestamptz not null default now(),
    receipt      text,
    submitted_at timestamptz
);
create index ix_books_files on books.files (book, year, month);
create unique index ux_books_submitted on books.files (book, year, month) where submitted_at is not null;

create function books.guard() returns trigger language plpgsql as $$
begin
    if tg_op = 'UPDATE' and old.submitted_at is null and new.submitted_at is not null
       and (new.id, new.book, new.year, new.month, new.file_name, new.sha256, new.content, new.row_count) =
           (old.id, old.book, old.year, old.month, old.file_name, old.sha256, old.content, old.row_count) then
        return new;
    end if;
    raise exception 'Los archivos generados no se modifican ni se borran' using errcode = '42501';
end $$;
create trigger files_guard before update or delete on books.files for each row execute function books.guard();
create trigger files_no_truncate before truncate on books.files for each statement execute function books.guard();
