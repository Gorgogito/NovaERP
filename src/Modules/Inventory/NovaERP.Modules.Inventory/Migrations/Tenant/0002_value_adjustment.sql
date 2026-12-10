-- Ajustes que cambian el valor del stock sin mover cantidad (diferencias de precio con el proveedor).
alter table inventory.movements drop constraint movements_kind_check;
alter table inventory.movements add constraint movements_kind_check
    check (kind in ('receipt', 'issue', 'transfer', 'adjustment_in', 'adjustment_out', 'reversal', 'value_adjustment'));
alter table inventory.ledger drop constraint ledger_qty_delta_check;
alter table inventory.ledger add constraint ledger_effect_check check (qty_delta <> 0 or value_delta <> 0);
