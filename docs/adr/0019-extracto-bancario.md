# ADR 0019 — Conciliación con extracto bancario

Fecha: 2026-12-10. Estado: aceptado.

## Decisión
- El extracto se importa por cuenta, como CSV con encabezados (Fecha, Descripción, Referencia opcional, e Importe con signo o Cargo y Abono).
  Es un formato genérico: cada banco exporta el suyo y no se implementó ninguno en particular.
- Volver a cargar un extracto solapado no duplica líneas.
- Casado automático solo cuando no hay duda: mismo importe y sentido, a 5 días o menos, un único candidato por línea y por movimiento.
  La coincidencia del número de operación decide primero.
- Casar concilia el movimiento con la fecha del banco. Mientras esté casado no se revierte ni se desconcilia por otra vía.
- Lo que el banco tiene y el sistema no (comisiones, ITF, intereses) se registra por asiento y la línea se descarta con un motivo.

## No incluido
- Crear el asiento de comisiones o intereses desde la línea.
- Casar una línea con varios movimientos (depósitos agrupados) o al revés.
- Saldo del extracto contra saldo contable.
