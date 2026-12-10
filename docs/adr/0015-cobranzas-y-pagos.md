# 0015 — Cobranzas, pagos, caja y bancos

**Estado:** aceptado (diciembre de 2026). **El tratamiento contable está sin validar por un contador.**

## Modelo
- Ventas y compras mantienen las cuentas por cobrar y por pagar a través de `IOpenItems`, dentro de la transacción del documento. Las notas de crédito y débito ajustan el saldo del comprobante.
- Saldo = importe + ajustes − cobros o pagos vigentes (vista `treasury.balances`). Negativo = saldo a favor del tercero, que se devuelve con un movimiento en sentido contrario.
- Un cobro o pago cancela uno o varios documentos del mismo tercero, total o parcialmente. Asiento: caja o banco contra la cuenta de control del documento (121 o 4212).
- Los pagos no se editan: se concilian o se revierten. Uno conciliado no se revierte sin quitar la conciliación.
- Con cobros o pagos aplicados no se anula el documento; mientras una baja está en curso no se puede cobrar.

## Límites
- Solo soles. Sin anticipos, detracciones, retenciones, percepciones, letras ni diferencias de cambio.
- La conciliación es manual, movimiento a movimiento: no se importa el estado de cuenta ni se concilian asientos manuales.
- La venta al contado también genera saldo: hay que registrar su cobro.
- Un comprobante rechazado por el OSE sigue como cuenta por cobrar (el ERP aún no puede revertir esa venta).
- Las facturas emitidas antes de este módulo no tienen saldo registrado.
- No se valida la obligación de usar medios de pago (bancarización).

## Saldos iniciales (2026-12-10)

Para empezar a usar el sistema se cargan deudas por documento y saldos de caja y bancos (`treasury.openings`). Cada uno genera un asiento de apertura contra la cuenta puente (591 por defecto), sin venta, compra, IGV ni stock. Se anulan mientras no tengan cobros o pagos. Falta la carga masiva (importar archivo).
