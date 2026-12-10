-- Documento de identidad del tercero, para la línea del asiento de cada cobro o pago.
alter table treasury.open_items add column party_doc_type text, add column party_doc_number text;
