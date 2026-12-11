# ADR 0018 — Retenciones y percepciones del IGV

Fecha: 2026-12-10. Estado: aceptado.

## Contexto
Criterios en `docs/contabilidad/criterios-contables.md` (A3.7). Faltaba registrar la retención y la percepción del IGV en cobros y pagos.

## Decisión
- **Plan de cuentas.** Solo las empresas nuevas reciben 4011 como cuenta de grupo con 40111 (IGV), 40113 (percepciones) y 40114 (retenciones).
  Las existentes conservan la 4011 como cuenta de detalle: la plantilla no crea subcuentas bajo una cuenta que admite asientos,
  y ventas, compras y tesorería siguen usando la 4011.
- **Registro.** Se hace en el cobro o pago, por documento: importe cancelado, retención o percepción y número del comprobante.
  La retención reduce lo que entra o sale de caja; la percepción lo aumenta. Revertir el movimiento revierte también estos importes.
- **Retención.** 3 % de cada pago (`tax.retention_rate`). No se retiene si el pago y la suma de los comprobantes pagados no superan
  S/ 700 (`tax.retention_threshold`), ni en operaciones sujetas a detracción. Para retener al pagar hay que registrar
  `tax.retention_agent = true`. Al cobrar se exige el número del comprobante del cliente.
- **Percepción como comprador.** El importe lo indica el usuario (la tasa la fija el proveedor); se rechaza si supera el 10 % del importe
  y se exige el número del comprobante del proveedor.
- **Percepción como vendedor.** Requiere `tax.perception_agent = true`. La tasa sale del régimen elegido (catálogo 22: 2 %, 1 % o 0,5 %).
  En la venta **al contado** va en la factura o boleta (operación 2001, leyenda 2000, cargo del catálogo 53, total con percepción) y las
  boletas la informan en el resumen diario. En la venta **al crédito** se percibe al cobrar.
- **Comprobantes electrónicos.** Al retener (pago) se emite el comprobante tipo 20, serie R001; al percibir (cobro), el tipo 40, serie P001.
  Se envían después de confirmar el movimiento. Revertir un movimiento con comprobante aceptado presenta el resumen de reversiones (RR)
  y el movimiento se revierte cuando se acepta; si el comprobante no llegó a enviarse, se descarta.
- **Percepción de importación.** Se registra aparte con el número de la DAM: cargo a la 40113 y abono a caja o banco.
- **Padrones.** Se cargan a mano en Parámetros (agentes de retención, agentes de percepción, buenos contribuyentes y exceptuados de
  percepción) y cada carga reemplaza el padrón. No se retiene a proveedores que figuren como buen contribuyente o agente; no se percibe a
  clientes agentes de retención o exceptuados. El importador acepta líneas separadas por `|`, `;`, tabulador o coma que contengan un RUC.
- **Cuentas.** Configurables con `tax.account.retention` y `tax.account.perception`.

Fuentes de la regla de retención: orientacion.sunat.gob.pe, preguntas frecuentes del Régimen de Retenciones (FAQ 2, 9, 15 y 17),
consultado el 2026-12-10. No se encontró norma que cambie la tasa del 3 % en 2026, con fuentes en su mayoría secundarias
(emprender.sunat.gob.pe, perugestiona.pe): confirmar con el contador. Las reglas de los XML salen de la hoja de validaciones de SUNAT.

## Límites
- Probado solo contra el emulador del OSE. No se obtuvo un XSD de los comprobantes de retención y percepción: falta homologarlos.
- No se confirmó el formato oficial de los archivos de padrones, y el sistema no los descarga.
- Las notas de crédito no ajustan la percepción: tras una nota total sobre una factura con percepción, ese importe sigue como saldo
  por cobrar y en la 40113. Para dejar sin efecto la venta completa se usa la baja. El tratamiento debe confirmarlo el contador.
- Un comprobante de retención o percepción rechazado no se reenvía: se revierte el movimiento y se registra de nuevo.
- El sistema no sabe si una operación está exonerada del régimen.
- No hay registro de retenciones como libro ni archivo para el PDT.

## Revisión contable de 2026-12-11 (A2, A4)

- **Retención obligatoria para el agente.** Con `tax.retention_agent` activo, un pago a una factura de más de S/ 700 de un proveedor con RUC (no excluido por padrón, sin detracción ni retención de renta) se rechaza si no lleva retención. Quien paga puede declarar «Sin retención» (`NoRetention`) cuando la operación no está sujeta; el sistema no sabe si es exonerada.
- **Fondos de detracciones.** Un depósito de detracción exige que la cuenta de caja o banco no comparta cuenta contable con otra cuenta activa. Se añaden `POST /api/treasury/tax-payments` (Dr 40… / Cr cuenta de tesorería) y `POST /api/treasury/transfers` (Dr destino / Cr origen, dos movimientos con un asiento que se revierten juntos) para pagar tributos con esos fondos y liberarlos a la cuenta operativa.
- La plantilla PCGE no incorpora 1041/1042: al hacer de la 104 una cuenta madre dejaría de admitir asientos. La empresa que quiera separar los fondos crea su subcuenta (p. ej. 1042, por confirmar con el contador) en el plan de cuentas.
