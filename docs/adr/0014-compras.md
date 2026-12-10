# 0014 — Compras

**Estado:** aceptado (diciembre de 2026). **El tratamiento contable está sin validar por un contador.**

## Flujo
Orden de compra (con aprobaciones, tipo `purchasing.order`) → recepción en almacén (parcial) → factura del proveedor (parcial). La orden se cierra sola cuando todo está recibido y facturado, o a mano si lo pendiente no llegará.

## Asientos (cuentas configurables)
| Momento | Debe | Haber |
|---|---|---|
| Recepción | 601 Compras | 4211 Por pagar, no emitidas |
| Recepción | 201 Existencias | 611 Variación de existencias |
| Factura (mercadería) | 4211, 4011 IGV | 4212 Por pagar, emitidas |
| Factura (servicios) | 639, 4011 IGV | 4212 |

Los importes parciales se calculan sobre el acumulado de la línea y, al facturar todo lo recibido, se usa el importe recibido: la 4211 queda saldada al céntimo.

## Decisiones y límites
- Solo comprobantes con crédito fiscal: factura (01) y recibo de servicios públicos (14). **No** hay boletas de compra, recibos por honorarios (con retención), liquidaciones de compra ni importaciones.
- El precio de la factura es el de la orden; solo se admite una diferencia de IGV de hasta 1.00. No hay diferencias de precio ni notas de crédito de proveedor.
- Solo soles. Sin detracciones, retenciones ni percepciones, y sin costos vinculados (fletes) en el costo.
- No se genera asiento de destino (elemento 9 / cuenta 79).
- Documentos registrados no se editan: se revierten (con contra-asiento y reversa de inventario). El mismo comprobante de un proveedor no se registra dos veces.
- La factura crea la cuenta por pagar en tesorería (`IOpenItems`).
- La plantilla PCGE añade 4211, 4212, 611 y 639. En empresas con la plantilla ya cargada, 421 sigue siendo de detalle: hay que volver a cargarla para tener las cuentas nuevas.

## Notas del proveedor (2026-12-10)

Sobre una factura registrada: devolución (07), rebaja (07) y aumento de precio (08). La devolución saca stock al costo promedio; la rebaja y el aumento cambian solo el valor del stock que queda (movimiento `value_adjustment`, sin cantidad) y la parte ya vendida va al costo de ventas (691). Reducen o aumentan la deuda y se pueden anular. Una factura con notas vigentes no se anula. Las recepciones entran al kardex por su importe exacto, así 601/611 y 20 cuadran.

## Gastos sin orden de compra (2026-12-10)

Factura, recibo por honorarios, boleta, ticket y servicios públicos, contra una cuenta del elemento 6. Solo factura y servicios públicos generan crédito fiscal. La retención de cuarta categoría (8 % sobre recibos mayores a S/ 1,500, salvo suspensión; parámetros editables) se calcula al registrar y se practica al pagar: la deuda se cancela por el bruto, sale de caja el neto y la diferencia queda en 40172. Pagar en efectivo una obligación desde S/ 2,000 exige confirmación explícita (bancarización). No hay detracciones, ni el destino 9x/79 de estos gastos. Las empresas que ya cargaron el PCGE deben volver a cargarlo para tener las cuentas 424 y 40172.
