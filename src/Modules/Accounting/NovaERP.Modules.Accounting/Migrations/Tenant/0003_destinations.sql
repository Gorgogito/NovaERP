-- Asientos de destino: cómo se reparte un gasto por naturaleza (62 a 68) en cuentas de costo analítico (clase 9).
create table accounting.destination_rules (
    source_prefix text not null check (source_prefix ~ '^6[2-8][0-9]*$'),
    target_code   text not null references accounting.accounts(code),
    percent       numeric(5,2) not null check (percent > 0 and percent <= 100),
    primary key (source_prefix, target_code)
);
