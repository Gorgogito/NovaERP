alter table books.files drop constraint files_book_check;
alter table books.files add constraint files_book_check check (book in ('5.1', '5.3', '6.1', '12.1', '13.1', 'rvie', 'rce'));
