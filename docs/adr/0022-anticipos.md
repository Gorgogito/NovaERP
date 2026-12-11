# ADR 0022: Anticipos de clientes y a proveedores

## Estado
Aceptado (diciembre de 2026).

## Contexto
Un pago adelantado necesita su propio comprobante, tributa IGV en ese momento y la factura final lo descuenta. SUNAT exige que la factura final referencie cada anticipo
(`PrepaidPayment`, `AdditionalDocumentReference`, descuento global del catálogo 53: 04, 05 o 06, y `PrepaidAmount`).

## Decisión

**Ventas**
- El anticipo se factura contra un pedido confirmado, por un importe y una afectación, sin mover stock. Asiento: 12 / 122 y 40111.
- La factura final descuenta **todos** los anticipos vigentes del pedido, que deben estar aceptados. Sus importes (base, IGV, total y cuenta por cobrar) quedan netos;
  las líneas y el XML muestran el valor completo. Asiento: 12 (saldo) y 122 / 70 y 40111 (del saldo).
- Los anticipos deben sumar menos que el total del pedido.
- Un anticipo solo admite nota de crédito total (devolución). No se anula si ya está descontado, y el pedido no se cancela con anticipos vigentes.

**Compras**
- El anticipo se registra con la factura del proveedor: 422 y 40111 / 4212.
- Las facturas siguientes de la orden descuentan los anticipos pendientes (todos, salvo que se elijan algunos); la que completa la orden debe descontarlos todos.

Las cuentas 122 y 422 se pueden cambiar con los parámetros `sales.account.advance` y `purchasing.account.advance`.

## Límites
- No hay notas de crédito sobre una factura que descontó anticipos (se anula dentro del plazo), ni notas sobre anticipos a proveedores.
- La factura de venta con anticipos no admite detracción ni percepción.
- No se admite el anticipo del 100 % (factura final en cero).
- Cobros adelantados sin comprobante (garantías) no se modelan.
- En compras, elegir qué anticipos se descuentan solo está en la API (`advanceIds`); la pantalla descuenta todos.
- El XML sigue las reglas de la hoja de validaciones y solo se probó contra el emulador, no contra beta de SUNAT u OSE.
