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
