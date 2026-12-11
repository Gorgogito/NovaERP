# Decisiones contables sobre los puntos por decidir (2026-12-11)

Decididas por el agente experto en contabilidad peruana a partir de `revision-asientos-2026-12-11.md`. **No sustituyen la revisión de un contador público colegiado.**
Marcas: **[V]** verificado en fuente oficial, **[PC]** por confirmar, **[JP]** juicio profesional.
Limitación: no se pudo leer el texto oficial del PCGE 2019 (gob.pe respondió 403; MEF y CPC no legibles). Toda numeración de cuentas viene de transcripciones secundarias y es [PC]. Lo tributario (boleta, percepción, retención, detracción) sí se verificó en SUNAT.

## Decisiones

| Punto | Decisión | Nivel |
|---|---|---|
| A5 percepción | La nota de crédito **no** modifica la percepción ya cobrada ni se devuelve (RS 058-2006/SUNAT art. 3.2 y 4). La percepción **aún no cobrada** se reduce en proporción a la nota. Avisar, no bloquear. | [V] regla; [JP] reducción de lo no cobrado |
| A5 detracción | Sin depósito: recalcular la detracción pendiente sobre el saldo ajustado (p. ej. factura 2,360 con detracción 283 y nota de 1,180: debe exigir 142, no 283). Con depósito: no se devuelve; los fondos sirven para pagar tributos o pedir libre disposición. Solo avisar. | [PC] (Informe 103-2013-SUNAT/4B0000 no leído); [V] destino de fondos (RS 183-2004 art. 24-25) |
| A5 retención recibida | No se devuelve; se descuenta de futuras retenciones del mismo proveedor. Solo avisar. | [V] |
| B1 | Mantener el reconocimiento a la fecha de la DAM. La 281 solo si al cierre hay mercadería embarcada con control transferido (FOB, CIF, CFR, FCA), sin DAM y por importe material; mientras, asiento manual de cierre con extorno. | [JP] |
| B2 | 609 con subcuentas: 60911 Transporte, 60912 Seguros, 60913 Derechos aduaneros, 60914 Comisiones, 60919 Otros (bajo 6091). | [PC] confianza alta |
| B3 | El IGV de importación se queda en 40111 (40115 solo aparece en una fuente secundaria). Parámetro `purchasing.account.igv_import`, por defecto 40111. El crédito fiscal nace al **pagar** el IGV en aduana: anotar en el RCE por la fecha de pago. | [PC] código; [V] momento |
| B4 | Sin cambio (percepción sufrida como débito en 40113). | [JP] |
| B5 | Si paga un agente de aduana que adelanta y factura: 4212 a su nombre. Si se paga directo a SUNAT: cuenta de la 40 (40151 Derechos arancelarios), parametrizable, como cuenta transitoria. | [PC] código; [JP] uso para IGV y percepción |
| B6 | Devolución a proveedor: 60/61 deben netear en cero; la diferencia entre la nota y el costo del kardex va a 69121 (haber si la nota supera el costo). A mediano plazo, valorizar la salida del kardex al importe de la nota. | [JP] |
| B7 | Cuenta según el motivo (catálogo 09): 06/07 devolución → 709; 04/05/08/09 descuentos, bonificación o disminución de valor → 741; 01/02/03 anulación o error → ingreso (709 si la venta es de un ejercicio anterior). Saldo acreedor en 1212: avisar al emitir y reclasificar al cierre con extorno. | [JP]; [PC] códigos de hijas |
| B8 | Numeración en la tabla de abajo; todo [PC]. | [PC] |
| B9 | El ajuste de `Revaluation.cs` es **correcto** (activos monetarios a compra, pasivos a venta, existencias y activos fijos no se ajustan, anticipos no se ajustan). Agregar pruebas, limitar el ajuste al último día del periodo y exigirlo al cerrar si hay saldos en moneda extranjera. | [V] tipo de cambio; [JP] resto |
| B10 | El tope es «**mayor a**» S/ 700 (SUNAT: «supere los S/ 700»); el código ya es correcto, solo se corrige el texto del parámetro. Boleta de contado: mantener 1212 y registrar el cobro en la misma transacción. | [V] «mayor a»; [JP] 1212 |
| B11 | Repartir el redondeo entre las líneas (mayor resto) para no generar céntimos; 676/776 solo si la diferencia es ≤ S/ 0.05; si es mayor, rechazar. | [JP] |

## Numeración de cuentas (todo [PC])

| Cuenta | Código y nombre | Confianza |
|---|---|---|
| Bancos | 104; 1041 operativas; 1042 fines específicos | alta |
| Por cobrar | 1212 emitidas en cartera; 122 anticipos de clientes | alta |
| Mercaderías | 2011; 20111 costo | alta |
| Existencias por recibir | 28; 281 mercaderías | alta |
| IGV | 4011; 40111 cuenta propia; 40113 percepciones; 40114 retenciones | alta |
| IGV importaciones | 40115 | baja a media (una sola fuente) |
| Derechos aduaneros | 4015; 40151 derechos arancelarios | media a alta |
| Renta 4.ª | 40172 | alta |
| Por pagar | 4211; 4212; 422 anticipos a proveedores | alta |
| Compras | 601; 6011; 609 → 6091 con 60911 a 60919 | alta |
| Variación de existencias | 611; 6111 | alta |
| Costo de ventas | 691; 6911; 6912; 69121 | media (rótulo por corregir) |
| Ventas de mercaderías | 701; 7012; 70121 | media (rótulo por corregir) |
| Ventas de servicios | 703 (según PCGE 2019, una fuente) o 704 (estructura 2010, otra fuente); subcuenta 70321 | media: **contradicción sin resolver** |
| Devoluciones y descuentos | 709; 741 | código alto, hijas bajo |
| Diferencia de cambio | 676; 776 | alta |
| Descuento por pronto pago | 675; 775 | media |

El PCGE 2026 (RCNC 002-2026-EF/30) es optativo y será obligatorio desde 2028-01-01: las cuentas deben seguir viviendo en parámetros para poder remapearlas.

## Qué programar, por prioridad

**Alta**
1. **A5, notas de crédito de venta:** leer `perception_rate/amount` y `detraction_percent/amount` de la factura; reducir la percepción no cobrada (`Dr 40113 / Cr 1212`) y recalcular la detracción pendiente; avisar en los demás casos (percepción cobrada, detracción depositada, retención).
2. **B7, cuenta por motivo:** parámetros `sales.account.returns` (709), `sales.account.returns_services` (709), `sales.account.discounts_granted` (741), con respaldo a las cuentas actuales; 709 y 741 en la plantilla de empresas nuevas y como cuentas nuevas sin reclasificar en las existentes.

**Media**
3. **B7, saldo acreedor en 1212:** aviso al emitir la nota; reclasificación al cierre `Dr 1212 / Cr 4699` con extorno (parámetro `sales.account.customer_credit`), calcada de `Revaluation.cs`.
4. **B2, B3, B5, importaciones:** costos en subcuentas 60911 a 60919 (parámetros `purchasing.account.cost_*`, respaldo a 609); separar flete y seguro en la solicitud; campo `igv_paid_date` para el RCE; pago directo a SUNAT con cuenta transitoria (40151). Para empresas existentes, operación opcional «Subdividir cuenta».
5. **B6, nota de crédito de compra:** `Dr 611` por la base de la nota, `Cr 201` por el costo del kardex, diferencia a 69121.
6. **B9:** pruebas (saldo abierto en dólares se ajusta; anticipo no; inventario no), ajuste solo al último día del periodo y exigirlo al cerrar.

**Baja**
7. **B1:** campo opcional `ship_date` y advertencia al cerrar; 28/281 en plantilla.
8. **B10:** corregir el texto del parámetro `sales.boleta.id_threshold`.
9. **B11:** repartir redondeo por mayor resto.
10. **A4:** para empresas nuevas, 104 madre con 1041 y 1042 y parámetros de Tesorería apuntando a ellas (las existentes no se migran).

## Lo que no se puede decidir sin el contador o el texto oficial

1. Texto oficial del PCGE 2019: grupos 70 y 69, 703 frente a 704, existencia de 40115, hijas de 709 y 741, 4015/40151, 1041/1042.
2. Informe 103-2013-SUNAT/4B0000 (nota de crédito sobre detracción depositada).
3. Umbral de detracción tras una nota (¿sigue sujeta si queda en S/ 700 o menos?).
4. Redondeo de la detracción a soles enteros (ADR 0017 lo mantiene por confirmar).
5. Tasas de percepción a la importación.
6. Cuenta del saldo a favor del cliente (4699, 122 u otra) y de la diferencia de B6 (69121 u otra): política contable.
7. Percepción en venta al contado: la ley la reconoce al cobrar y el sistema la registra en la factura; confirmar que no genera diferencia.
8. Fecha de anotación del crédito fiscal de importación (DL 1669 podría acortar el plazo de 12 meses).
9. Cuenta de redondeo (659/759) si el contador prefiere una a repartir el redondeo.

## Efecto sobre A1 a A4
Sin conflicto. A5 se apoya en `/tax-payments` y `/transfers` para usar los fondos de detracciones que no se devuelven. A3 debería sumar `igv_paid_date` al aviso.

## Estado de implementación (2026-12-11)

| Punto | Estado |
|---|---|
| A5 | Hecho. La nota de crédito de venta reduce la percepción no cobrada (`Dr 40113 / Cr 1212`) y recalcula la detracción pendiente; la percepción cobrada, el depósito de detracción y la retención solo avisan (`Warnings` de la nota, que la pantalla muestra). Un ajuste de la nota guarda lo reducido y lo devuelve si la nota se anula. |
| B7 | Hecho. La cuenta de la nota de crédito depende del motivo (709 devoluciones, 741 descuentos y disminuciones, ingreso para anulaciones del mismo ejercicio, 709 si es de ejercicio anterior). Parámetros opcionales `sales.account.returns`, `returns_services`, `discounts_granted`; sin ellos se usa 709 o 741 si existen en el plan y, si no, las cuentas de ingresos. Reclasificación al cierre de saldos a favor de clientes (`POST /api/treasury/customer-credit-reclassification`, cuenta 4699 o parámetro `sales.account.customer_credit`, con extorno), con botón en Caja y bancos. |
| B2 | Hecho. Flete, seguro y derechos van a 60911, 60912 y 60913 (parámetros `purchasing.account.cost_freight`, `cost_insurance`, `cost_duties`). La solicitud admite `Insurance` (parte del flete y seguro). Las empresas con la 609 como cuenta de detalle siguen usándola. La plantilla de empresas nuevas lleva 6091 con 60911 a 60914 y 60919. Comisión del agente (60914) y otros (60919): sin campo propio todavía. |
| B3 | Hecho. Parámetro `purchasing.account.igv_import` (por defecto 40111); `IgvPaidDate` guarda la fecha de pago del IGV, con la que la DAM se anota en el registro de compras, y la orden avisa si cae en otro mes. |
| B5 | Hecho. `CustomsPaidTo = "sunat"` lleva los tributos a 40151 (parámetro `purchasing.account.customs_payable`). Plantilla con 4015 y 40151. |
| B6 | Hecho. En la devolución a proveedor, 61 toma el valor de la nota y la diferencia con el costo de salida va a 69121; 60 y 61 netean en cero. |
| B8 | Sin cambio de códigos: sigue por confirmar contra el PCGE oficial. Las cuentas viven en parámetros. |
| B9 | El criterio se valida (la lista de ajustables es cerrada: documentos en moneda extranjera y bancos; no se ajustan existencias ni anticipos). Pendiente: exigir el ajuste al cerrar el periodo y limitarlo al último día del mes. |
| B10 | Hecho. Texto del parámetro corregido: «mayor a» S/ 700. |
| B11 | Hecho. La deuda en soles es la suma de las partes convertidas (sin céntimos); 676/776 solo para diferencias de hasta S/ 0.05; si es mayor se rechaza. |
| B1 | Parcial. 281 en la plantilla; el asiento de mercadería en tránsito sigue siendo manual y falta el campo de fecha de embarque con su aviso al cierre. |
| A4 | Hecho para empresas nuevas: la plantilla trae 104 como cuenta general con 1041 (operativas) y 1042 (detracciones); las pantallas proponen 1041. Las empresas existentes no se migran. |
