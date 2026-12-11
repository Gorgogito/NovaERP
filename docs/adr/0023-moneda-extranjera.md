# ADR 0023: Moneda extranjera

## Estado
Aceptado (diciembre de 2026).

## Decisión
- El diario y el inventario se llevan en soles; cada línea de un documento en dólares o euros conserva la moneda y el importe original.
- Los documentos guardan sus importes en su moneda y su tipo de cambio: **venta SBS** a la fecha de emisión (el mismo del IGV). Sin tipo de cambio cargado no se emite.
- Compras: la recepción ingresa al kardex al tipo de cambio de la recepción; la factura salda «por facturar» por esos mismos soles y la diferencia va a la 676 / 776
  (67 / 77 en empresas cuyo plan no las desagrega).
- Cobros y pagos en la misma moneda del documento y desde una cuenta en esa moneda. Cobros al tipo **compra**, pagos al **venta**, o el que aplicó el banco.
  Se da de baja el saldo por sus soles de origen; la diferencia es realizada.
- Cierre: ajuste de saldos y bancos (activos a compra, pasivos a venta) a una fecha pasada, con extorno al día siguiente.
- Los registros de ventas y compras (SIRE/PLE) se informan en soles con la moneda y el tipo de cambio.
- Los precios de lista están en soles: en otra moneda se indica el precio. Los límites de aprobación comparan en soles.

## Límites (aún no soportado en moneda extranjera)
Detracción, retención y percepción; anticipos; notas de proveedor; gastos sin orden de compra; saldos iniciales; cobrar un documento en dólares con una cuenta en soles.
Los tipos de cambio se cargan a mano (no se descargan de la SBS). El criterio de tipo de cambio por operación está marcado **[JP]** en
`docs/contabilidad/criterios-contables.md`: debe confirmarlo el contador.
