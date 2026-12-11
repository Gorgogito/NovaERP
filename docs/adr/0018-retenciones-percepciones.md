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
- **Percepción.** El importe lo indica el usuario (la tasa depende del bien y del cliente); se rechaza si supera el 10 % del importe.
  Al pagar se exige el número del comprobante del proveedor.
- **Cuentas.** Configurables con `tax.account.retention` y `tax.account.perception`.

Fuentes de la regla de retención: orientacion.sunat.gob.pe, preguntas frecuentes del Régimen de Retenciones (FAQ 2, 9, 15 y 17),
consultado el 2026-12-10. La vigencia de la tasa en 2026 no se pudo confirmar en esas páginas: verificar con el contador.

## No incluido
- Comprobantes electrónicos de retención y de percepción (XML y envío a SUNAT).
- Percepción como vendedor dentro de la factura (operación 2001, leyenda 2000, cargo del catálogo 53) y percepción de importación.
- Padrones de agentes y de exclusiones: el sistema no sabe si un proveedor está excluido ni si la operación está exonerada.
- Registro de retenciones como libro o archivo para el PDT.
