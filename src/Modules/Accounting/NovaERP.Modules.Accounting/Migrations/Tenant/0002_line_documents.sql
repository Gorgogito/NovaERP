-- Datos que piden el Libro Diario y el Mayor electrónicos: tercero y comprobante por línea, y tipo de asiento.
alter table accounting.journal_entries add column kind text not null default 'movement' check (kind in ('opening', 'movement', 'closing'));
alter table accounting.journal_lines
    add column party_doc_type   text,
    add column party_doc_number text,
    add column doc_type         text,
    add column doc_series       text,
    add column doc_number       text,
    add column issue_date       date,
    add column due_date         date;
