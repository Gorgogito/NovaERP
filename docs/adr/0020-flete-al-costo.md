# ADR 0020 — Flete de compra como costo

Fecha: 2026-12-10. Estado: aceptado. Criterio: `docs/contabilidad/criterios-contables.md`, A3.10.

## Decisión
- El flete se registra como un gasto sin orden de compra en la cuenta 609, indicando las recepciones que transportó.
- El importe sin IGV se reparte entre las líneas recibidas por valor o por cantidad.
- El stock que quede sube de valor (cargo a la 201 contra la variación de existencias); lo que corresponde a unidades ya vendidas va
  al costo de ventas. Con costo promedio no se rastrea qué unidades se vendieron: se compara el saldo actual con lo recibido.
- Mientras el flete esté vigente, la recepción no se revierte. Anular el gasto revierte también el ajuste del stock.

## No incluido
- Reparto por peso o volumen.
- Flete en la misma factura de la mercadería o registrado antes de recibirla.
