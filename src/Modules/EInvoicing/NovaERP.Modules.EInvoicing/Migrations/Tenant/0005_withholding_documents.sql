-- Comprobantes de retención (20) y de percepción (40), y su resumen de reversiones.
alter table einvoicing.documents drop constraint documents_doc_type_code_check;
alter table einvoicing.documents add constraint documents_doc_type_code_check check (doc_type_code in ('01', '03', '07', '08', '20', '40'));
alter table einvoicing.batches drop constraint batches_kind_check;
alter table einvoicing.batches add constraint batches_kind_check check (kind in ('summary', 'voided', 'reversal'));
