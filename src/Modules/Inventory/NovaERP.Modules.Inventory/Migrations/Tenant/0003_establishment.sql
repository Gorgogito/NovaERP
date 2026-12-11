alter table inventory.warehouses add column establishment text not null default '0000' check (establishment ~ '^[0-9]{4}$');
