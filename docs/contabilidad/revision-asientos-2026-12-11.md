# Revisión de asientos generados (2026-12-11)

Revisión hecha por un agente experto en contabilidad peruana sobre los 50 asientos que NovaERP generó en la empresa de pruebas `demo7`
(ventas, boletas, notas, cobros con detracción y percepción, pagos con retención, pago en dólares, importación con DAM, flete como costo, anulaciones).
**No sustituye la revisión de un contador público colegiado.** Marcas: **[V]** verificado con fuente, **[PC]** por confirmar, **[JP]** juicio profesional.

**Resultado general:** ningún asiento tiene signo invertido ni base mal calculada; todos cuadran (balance de comprobación 65,175.87 = 65,175.87)
y las reversas son espejo exacto. Los riesgos están en controles que faltan y en criterios que debe decidir el contador.
No se pudo contrastar la numeración de cuentas con el texto oficial del PCGE 2019 (el PDF de gob.pe respondió 403): todo lo de numeración es [PC].

## Riesgos reales

**Estado (2026-12-11):** A1, A2, A3 y A4 implementados (ver ADR 0018 y 0024). A4 no crea 1042 en la plantilla; A5 y los criterios B siguen por decidir.

| N.º | Asunto | Propuesta |
|---|---|---|
| A1 | **Percepción de importación duplicable.** La importación ya carga `Dr 40113` y deja la percepción por pagar dentro de la 4212 de aduana; el endpoint `/import-perceptions` de Tesorería vuelve a hacer `Dr 40113 / Cr 104` con la DAM como texto libre, sin vínculo ni control. | Rechazar `/import-perceptions` para una DAM que ya tenga percepción registrada (o retirarlo para DAM del sistema): un solo camino, la 4212 de aduana cancelada por Tesorería. |
| A2 | **La retención del IGV nunca es obligatoria**; el sistema solo rechaza excesos. Con `tax.retention_agent = true`, un pago a una factura de más de S/ 700 de un proveedor con RUC no excluido debería proponer la retención. [V] SUNAT: se calcula sobre cada pago parcial y se retiene aunque el pago sea ≤ 700 si el comprobante supera 700. | Proponer o exigir decisión explícita de retener. Por confirmar si el parámetro de agente estaba activo en PG-00000001. |
| A3 | **IGV y percepción de la DAM se digitan sin validación** (AS-45: IGV 350; con CIF 1,980 + arancel 100 a 18 % saldría 374.40). Las tasas de percepción a la importación son [PC]. | Advertir (sin bloquear) cuando el IGV digitado difiera de 18 % × (CIF + derechos); pedir subpartida o tasa de percepción. |
| A4 | **Detracción depositada en la 104 genérica** (AS-24): mezcla fondos restringidos con efectivo disponible. Estructura correcta (`Dr 104 / Cr 1212`; 12 % de 2,124 = 254.88, redondeo a 255 [V] R.S. 178-2005). Falta el flujo de pagar tributos con cargo a la cuenta de detracciones y el de liberar fondos; no hay demo de detracciones de compras. | [PC] crear 1042 «cuentas corrientes para fines específicos» en la plantilla, o exigir cuenta contable distinta cuando el medio es `detraction`. |
| A5 | **Nota de crédito de venta no ajusta la detracción ni la percepción** del comprobante original. | [PC] tratamiento fiscal por confirmar con el contador. |

## Criterios que debe decidir el contador

- **B1** Importación sin cuenta 281 (mercadería en tránsito): todo se reconoce a la fecha de la DAM; la diferencia de cambio entre embarque y DAM no aparece. [JP] aceptable para una pyme sin tránsito material.
- **B2** Costos vinculados en la 609 madre (flete, seguro y arancel mezclados): se sugieren subcuentas (60911, 60912, 60913). Coherente con NIC 2. [JP]
- **B3** IGV de importación en la 40111 junto con el de compras locales; existe una 40115 «IGV – importaciones» que se debe verificar en el PCGE oficial. El crédito nace al pagar el IGV: marcar la fecha de pago para el RCE. [PC]
- **B4** Percepción sufrida de importación como débito en 40113: correcto (activo, pago a cuenta del IGV). ✓
- **B5** Tributos aduaneros por pagar en la 4212 a un «proveedor»: correcto si paga un agente de aduana que adelanta y factura; si se paga directo a SUNAT, lo más propio sería una cuenta de la 40. [PC]
- **B6** Nota de crédito de compra por devolución con diferencia de costo (AS-8: 700 contra 530 a costo promedio): 170 quedan como menor costo en 60/61; confirmar que el cierre traslade a 69 o decidir que vayan a 69121. [JP]
- **B7** Nota de crédito de venta siempre a la cuenta de ingresos; el PCGE tiene 709 (devoluciones) y 741 (descuentos posteriores). Una NC sobre una factura ya cobrada deja saldo acreedor en 1212: reclasificar a pasivo al cierre o devolver el dinero. [JP]
- **B8** Numeración 70121 / 69121 / 703 / 704 sin verificar contra el PCGE oficial; hay cuentas usadas a 3 y a 5 dígitos: el plan del libro 5.3 debe ser consistente. [PC]
- **B9** No hay ajuste de diferencia de cambio al cierre sobre saldos abiertos en dólares en esta muestra: verificar el proceso de cierre.
- **B10** Boletas: confirmar si el tope de identificación es «mayor a» o «desde» S/ 700 (el código lo marca como «verificar»). Boleta de contado a la 1212 como paso intermedio: [JP].
- **B11** Los céntimos de redondeo de la importación van a 676/776; aceptable por materialidad, no es diferencia de cambio real. [JP]

## Confirmado como correcto

Ventas con IGV 18 % y costo de ventas (AS-2, 3, 22, 23, 48, 49); cobro simple (AS-4); cobro con percepción 2 % acreditada en 40113 (AS-25); pago simple (AS-15); pago con retención 3 % en 40114 (AS-26);
pago en dólares con pérdida de 55 a 676 (AS-27); recepción y factura de compra (AS-6, 7); gastos (AS-1, 9); anticipo (AS-11); flete como costo vinculado (AS-47);
importación cuadrada, con IGV y percepción fuera del costo y reversa espejo (AS-45, 46); anulaciones espejo exacto; retención de renta de 4.ª según criterio A3.2 (sin asiento de demo).

## Fuentes
SUNAT: preguntas frecuentes del régimen de retenciones y régimen de retención del IGV (3 %); SUNAT orientación: preguntas frecuentes de detracciones; BBVA Perú y Noticiero Contable (secundarias).
