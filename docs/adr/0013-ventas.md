# ADR 0013 — Ventas: cotización, pedido y factura

- **Estado:** aceptada (rebanada 5b) · **Fecha:** 2026-12-09

## Contexto
Primer flujo transaccional completo. Usa aprobaciones (ADR 0009), inventario (ADR 0012) y contabilidad (ADR 0010) solo a través de sus `*.Contracts`.

## Decisiones
- **Documentos:** cotización (`CT`) → pedido (`PE`) → factura (`F###`). Convertir una cotización crea un pedido borrador nuevo (con los precios y la fecha de hoy) y deja la cotización en `converted`.
- **Entrega:** en esta versión **no hay documento de entrega separado**: la salida de stock se hace al facturar. La guía de remisión (GRE) y la entrega previa a la factura quedan pendientes.
- **Estados del pedido:** `draft → pending_approval → confirmed → invoiced`, y `cancelled`. Editar un pedido pendiente cancela su solicitud de aprobación y lo vuelve a borrador.
- **Aprobación:** al confirmar se consulta `IApprovalGate` con el total y el mayor descuento de línea. Si queda pendiente, quien confirma vuelve a llamar tras la decisión; no hay notificación automática.
- **Importes:** precios sin IGV; el IGV se calcula sobre la base imponible total (no por línea); gravado, exonerado e inafecto se separan según la afectación del artículo. Los importes se congelan al guardar.
- **Facturar (una sola transacción):** salida de inventario (costo promedio) → número de factura (sin saltos) → asiento (cuentas por cobrar contra ingresos por bienes/servicios e IGV; costo de ventas contra existencias) → comprobante. Si algo falla, no queda nada ni se consume número. Un pedido se factura una sola vez (`order_id` único). Los comprobantes son de solo añadir.
- **Parámetros con vigencia:** tasa de IGV y cuentas contables. "Aplicar valores sugeridos" los registra de forma auditada, con la fuente indicada.

## Salvedades
- La tasa del IGV (18 %) y las cuentas sugeridas (121, 701, 704, 4011, 691, 201) **no están validadas por un contador**.
- Las series de factura se limitan a `F` + 3 caracteres (confirmado: serie de 4 caracteres que inicia con F, correlativo hasta 8 posiciones; ver `docs/09`). Los códigos de tipo de documento y de afectación del IGV **sí** se verificaron contra el anexo oficial de SUNAT (`docs/09`); **boletas, notas de crédito/débito y envío al OSE no están implementados**: la factura todavía **no es un comprobante electrónico válido**.
- No hay control de límite de crédito, moneda extranjera, descuentos globales, detracciones ni percepciones.
- Con el pedido en borrador no se reserva stock: un pedido confirmado puede fallar al facturar por stock insuficiente.

## Ampliación: boletas, notas y anulación
La factura y la boleta comparten `sales.invoices` (`doc_type_code`). Las notas viven en `sales.notes` y las anulaciones aplicadas en `sales.voidings`; nada se edita ni se borra. Las notas de crédito revierten las cuentas de ingreso de la venta (el PCGE ofrece cuentas específicas de devoluciones y descuentos) y las notas de débito usan 77 (intereses) y 75 (penalidades) por parámetro. **Debe validarlo un contador.** Ver detalles en el ADR 0006.

## Comprobantes rechazados (2026-12-10)

Un comprobante rechazado por SUNAT/OSE no tiene validez. El ERP no lo revierte solo: un usuario con `sales.void` usa **Revertir**, que deshace asiento, salida de stock y saldo por cobrar y lo registra en `sales.voidings`. El contra-asiento lleva la fecha del comprobante si el periodo sigue abierto (si no, la de hoy); el stock se revierte hoy. Desde que llega el rechazo, el saldo queda retenido (no admite cobros). En una factura, el pedido vuelve a «confirmado» y se factura con otro número (el rechazado no se reutiliza). Con cobros aplicados hay que revertirlos antes. La unicidad «un comprobante vigente por pedido» la garantiza un trigger.

La misma regla de saldo impide anular una nota de débito ya cobrada.

### Reemitir (2026-12-10)

Cuando la operación sí ocurrió, **Reemitir** (`sales.void` y `sales.invoice`) sustituye al rechazado sin tocar el kardex: contra-asiento, el mismo asiento (mismas cuentas e importes) con el número nuevo, y el comprobante nuevo hereda el movimiento de stock, su costo, el saldo y los cobros. Cantidades, precios y cuentas no cambian; los datos del cliente se toman del maestro actual. Sirve para facturas, boletas y notas.

- Fecha de emisión: la original si no han pasado más de 3 días calendario; si no, la de hoy. Puede indicarse otra, nunca anterior a la original.
- Los asientos llevan la fecha de la operación original si su periodo sigue abierto (si no, la de hoy). El comprobante guarda `operation_date` y `replaces_id`.
- Si el reemplazo se emite en otro mes, el reemplazo SIRE de ventas avisa: el periodo del IGV lo decide el contador.
- Los cobros siguen aplicados al mismo saldo; su asiento conserva la referencia al número rechazado.
