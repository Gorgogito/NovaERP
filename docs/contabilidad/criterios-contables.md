# Criterios contables de NovaERP

Fecha de elaboración y de consulta de las fuentes: **2026-12-10**. Autor: asistente con rol de contador (ver `.claude/agents/contador-peruano.md`).

Estos criterios **no sustituyen la revisión de un contador público responsable**. Convenciones: **[V]** verificado (con URL), **[PC]** por confirmar, **[JP]** juicio profesional (propuesta, no norma).

## A1. Comprobante de venta rechazado por SUNAT/OSE

### A1.1 Primero, distinguir qué pasó

| Situación | Cómo se reconoce | Efecto | Qué hace el ERP |
|---|---|---|---|
| Sin respuesta | Timeout, corte, respuesta ilegible | Ninguno todavía | `send_error`: reintentar el **mismo XML**. No revertir. |
| Excepción (códigos 0100 a 1999) | Error de formato o de servicio | El documento queda como no informado; se corrige y se vuelve a enviar [V1] | Mantener `send_error`, no `rejected`. |
| «Ya registrado» (p. ej. 1033) | Número recibido antes | Puede estar aceptado [PC] | Consultar la constancia antes de decidir. |
| **Rechazo** (códigos 2000 a 3999; en SEE-OSE, «comunicación de inconsistencias») | CDR rechazada o comunicación de inconsistencias | El documento no es comprobante | Flujo A1.3 en adelante. |
| Observación (4000 en adelante) | CDR aceptada con notas | Válido [V1] | `accepted`, guardar observaciones. |
| Resumen diario o comunicación de baja rechazados | CDR del envío | Se rechaza el envío completo; **los números de las boletas no se invalidan** [V1] | Las boletas siguen `pending`; corregir y reenviar. No revertir. |

- **[V]** En SEE-OSE (el que usa NovaERP), si el ejemplar no cumple las condiciones de emisión, el OSE no emite CDR: envía una *comunicación de inconsistencias* (art. 16.3 de la RS 117-2017/SUNAT, texto original; [V2]). El adaptador del OSE real debe traducirla a `rejected`. El emulador hoy devuelve una CDR de rechazo.
- Los códigos de rechazo reales del OSE contratado deben mapearse en la homologación **[PC]**.

### A1.2 Efecto tributario

- **[V]** El documento rechazado no tiene validez tributaria; el emisor debe emitir otro corrigiendo la causa [V3].
- **[V]** El rechazo **no borra la operación**. En la venta de bienes el IGV nace con la emisión del comprobante o con la entrega, lo que ocurra primero; en servicios, con la emisión o la percepción del pago (art. 4 TUO Ley del IGV) [V4]. Si se entregó la mercadería o se prestó y cobró el servicio, el IGV y el ingreso existen y falta el comprobante que los sustente.
- **[JP]** No emitir el comprobante de reemplazo a tiempo expone a la infracción por no emitir comprobante (art. 174 numeral 1 del Código Tributario) **[PC]**.
- Una factura rechazada no da crédito fiscal al cliente: si se le entregó, hay que entregarle la nueva [V5].

### A1.3 El número no se reutiliza

- **[V]** Factura, nota de crédito o nota de débito rechazada: el número queda inutilizado y se usa otra numeración [V5] (pregunta 5) y [V1].
- **[V]** No se incluye en la comunicación de baja [V5] (pregunta 7).
- **[PC]** La FAQ y el manual son del SEE del contribuyente. Para SEE-OSE, la condición de emisión exige que el OSE «no haya recibido con anterioridad un ejemplar con la misma numeración» (art. 13.2.b RS 117-2017 [V2]), lo que apunta al mismo resultado. Regla del ERP: **no reutilizar nunca**, sin excepciones configurables hasta homologar.
- Boleta: si se rechaza el **resumen**, el número no se pierde (A1.1). Si se envía individualmente al OSE y es observada con inconsistencias, tratarla como la factura **[JP]**.

### A1.4 Criterio de proceso (recomendado) **[JP]**

**No revertir automáticamente al recibir el rechazo.** La respuesta es asíncrona y no demuestra que la venta no ocurrió. Estado nuevo: `rechazado, por regularizar`.

Mientras esté pendiente:
1. El asiento y el inventario se mantienen (reflejan el hecho económico).
2. El saldo por cobrar queda **retenido** (`on_hold`): no se cobra contra un número sin validez.
3. No se permiten notas ni baja sobre ese comprobante.
4. Alerta visible desde el primer minuto y **bloqueo del cierre del periodo** y de la generación de libros mientras haya rechazados sin regularizar.

El usuario elige una de dos salidas (permiso propio, motivo obligatorio, auditado, todo en una transacción):

| Salida | Cuándo | Asiento | Inventario | Cuenta por cobrar | Pedido |
|---|---|---|---|---|---|
| **Reemitir** (por defecto) | La operación es real | Contra-asiento del original y asiento nuevo con el número nuevo | **No se mueve**; el movimiento y su costo se enlazan al comprobante nuevo | Se cancela la vieja y se crea la nueva | Sigue `invoiced` |
| **Anular la operación** | No hubo entrega, o la mercadería volvió | Contra-asiento | Reversa del movimiento | Se cancela | Vuelve a `confirmed` (o `cancelled`, a elección) |

Si había cobros aplicados (cobro al contado antes de la respuesta): «Reemitir» **traslada la aplicación** a la cuenta por cobrar nueva (sin asiento si la cuenta contable es la misma); «Anular» exige antes revertir el cobro o devolver el dinero.

### A1.5 Asientos (factura de 100 + IGV, costo 60; tasa solo ilustrativa)

Original (ya registrado al emitir F001-10):

| Cuenta | Debe | Haber |
|---|---|---|
| 1212 (hoy 121) | 118.00 | |
| 70 Ventas | | 100.00 |
| 40111 (hoy 4011) | | 18.00 |
| 691 | 60.00 | |
| 201 | | 60.00 |

Al regularizar, **contra-asiento**: las mismas líneas invertidas, glosa `Rechazo SUNAT <código> de F001-10`.
Si se reemite, **asiento nuevo** de F001-11 idéntico al original (incluidas 691/201 por el mismo costo, sin movimiento de kardex nuevo).

Boleta: igual. Nota de crédito rechazada: contra-asiento de la nota (vuelve a existir el cargo en 121 y el ingreso e IGV); se anula su ajuste del saldo; la factura original queda intacta. Si la nota devolvió stock: al **reemitir** la nota no se mueve el stock; al **desistir**, se revierte la entrada (puede fallar por stock insuficiente: se informa y queda pendiente). Nota de débito: contra-asiento y anulación del ajuste.

### A1.6 Con qué fecha

| Elemento | Regla **[JP]** |
|---|---|
| Contra-asiento | Misma fecha contable del original si su periodo está abierto (el número rechazado queda en cero dentro del mes). Si está cerrado, fecha de hoy, previa autorización. |
| Reversa de inventario (solo al anular) | Fecha de hoy (el kardex no admite fechas anteriores al último movimiento, ADR 0012). |
| Comprobante de reemplazo | Fecha de emisión = la del original si aún está dentro del plazo de envío: **hasta 3 días calendario contados desde el día siguiente a la emisión** [V6]. Fuera de plazo, fecha de hoy y advertencia: la emisión es tardía. |
| IGV si el reemplazo cae en otro mes | Pertenece al mes en que nació la obligación (entrega o primera emisión) [V4]. El ERP debe guardar `fecha_operacion` aparte de `fecha_emision` y el contador decide su declaración **[PC]**. |

Nota: en el SEE-OSE, lo recibido fuera de plazo no tiene calidad de factura [V6]; la pantalla debe mostrar los días restantes.

### A1.7 Cómo se informa en los registros

Las fuentes no coinciden según la época del registro:

- **[V]** **SIRE (RVIE), vigente: no anotar los rechazados.** La Tabla 9 del Anexo 1 de la RS 112-2021 define «Rechazado»: el XML no pasó las validaciones, no existe comprobante de pago y el número se inutiliza [V7]. El Anexo 3 modificado por la RS 000138-2023 solo manda anotar en cero las bajas y los documentos físicos anulados; la mención a «comprobantes electrónicos con CDR distinto a aceptado» del texto de 2021 fue retirada [V8].
- **[V]** La FAQ antigua del SEE dice que la numeración rechazada se anota como anulada con valores en cero [V5] (pregunta 6). Aplicarlo solo a registros PLE o antiguos: en PLE 14.1, campo 35 = `2` (inutilizado) e importes 0.00.
- NovaERP los lista en el reporte de conciliación con la propuesta y no los envía en el archivo RVIE.
- Libro Diario: aparecen el asiento y su contra-asiento (los asientos no se borran). Suman cero.
- Boleta en resumen rechazado: no se informa nada especial; irá en el resumen corregido.

### A1.8 Reglas para programar

Estas reglas se escribieron antes de la implementación de `revert-rejected`. El estado actual y lo que falta están en A2.0.

1. `rechazado` es final para el documento electrónico (ya es así). Añadir `resolution` (`pending`, `replaced`, `cancelled`) en una tabla aparte, como `sales.voidings` (los comprobantes son de solo añadir).
2. `sales.invoices.order_id` es único: debe permitir **un solo comprobante vigente** por pedido (índice parcial o tabla de reemplazos). Guardar `replaces_id`.
3. **Corregir:** `LoadOriginalAsync` (notas) y el control de «notas vigentes» de la baja solo excluyen notas anuladas. Una nota rechazada sigue consumiendo cantidad, importe e IGV de la factura, mantiene reducido el saldo y bloquea la baja. Deben excluirse también las rechazadas.
4. El reporte de ventas y la conciliación 12/40/70 excluyen los rechazados regularizados.
5. Boleta incluida en un resumen que se rechaza por un dato de esa boleta: el XML firmado es inmutable, así que debe poder excluirse del resumen y regularizarse como rechazada; hoy quedaría `pending` para siempre.
6. Pruebas mínimas: rechazo y reemisión sin doble salida de stock; rechazo y anulación; nota rechazada y nueva nota por el total; periodo cerrado; cobro previo.

### A1.9 Fuentes de A1

- [V1] Listado de errores / manual del programador SUNAT, reproducido por un tercero: https://llama.pe/listado-de-errores-manual-del-programador-factura-electronica-sunat (el manual original en cpe.sunat.gob.pe no se pudo descargar).
- [V2] RS 117-2017/SUNAT (texto original, arts. 13, 16 y 17): https://www.sunat.gob.pe/legislacion/superin/2017/117-2017.pdf
- [V3] https://orientacion.sunat.gob.pe/3529-operatividad y https://orientacion.sunat.gob.pe/12-constancia-de-recepcion-conservacion-otorgamiento
- [V4] TUO Ley del IGV, art. 4: https://www.sunat.gob.pe/legislacion/tributaria/igv/ley/capitul1.htm
- [V5] SUNAT, preguntas frecuentes SEE desde sistemas del contribuyente: http://contenido.app.sunat.gob.pe/insc/ComprobantesDePago+Electronicos/FAQ_desde_sistemas_contrib.pdf (documento antiguo)
- [V6] RS 000048-2026/SUNAT, art. que modifica el 15.1 de la RS 117-2017: https://www.sunat.gob.pe/legislacion/superin/2026/000048-2026.pdf. Su vigencia se pospuso al **1 de enero de 2027**: https://busquedas.elperuano.pe/dispositivo/NL/2538547-1
- [V7] RS 112-2021, Anexo 1: https://www.sunat.gob.pe/legislacion/superin/2021/anexo-112-2021.pdf
- [V8] RS 000138-2023, anexo III: https://www.sunat.gob.pe/legislacion/superin/2023/anexoIII-000138-2023.pdf

## A2. Revisión de los asientos por defecto

Revisado contra el código al 2026-12-10, que ya incluye la reversión por rechazo (`revert-rejected`). Plan de referencia: **PCGE Modificado 2019**, obligatorio hasta el 31-12-2027. El PCGE 2026 (Resolución CNC 002-2026-EF/30) es obligatorio desde el 1-1-2028 y optativo antes **[V]** [A1][A2].

### A2.0 Lo implementado para rechazos frente a A1

Correcto: retiene el saldo, exige estado `rejected`, el contra-asiento lleva la fecha del original, las notas revertidas dejan de consumir saldo y el pedido puede facturarse con otro número.

Pendiente:
1. ~~No existe «Reemitir» sin mover stock.~~ Implementado (`reissue`, con `replaces_id` y `operation_date`). Por confirmar con el contador: en qué periodo se declara el IGV cuando el reemplazo cae en otro mes, y que el asiento del cobro previo conserve la referencia al número rechazado.
2. ~~Bloqueo del cierre con rechazados sin revertir.~~ Implementado (el cierre responde con la lista). La generación de RVIE/RCE ya se bloqueaba; los libros contables avisan.
3. ~~Distinguir baja de rechazo.~~ Los registros lo hacen por el estado de `einvoicing.documents`: el rechazado no va y la baja va en cero.
4. ~~Boleta con resumen rechazado por un dato suyo.~~ Implementado: «Excluir del resumen» la deja rechazada para reemitir o revertir.

### A2.1 Prioridad 1 (corregir antes de producir libros)

| # | Hallazgo | Cambio |
|---|---|---|
| 1 | **Ventas de servicios van a la 704**, que en el PCGE 2019 es «Subproductos, desechos y desperdicios» (era «Prestación de servicios» en el plan anterior). La plantilla la rotula mal **[V]** [A3]. | Usar 703 (venta local, terceros: 70321). Renombrar 704 en `pcge-inicial.csv`, cambiar el parámetro y, si hay datos, asiento de reclasificación. |
| 2 | **Plazo de la baja** contado desde `accepted_at` (7 días). Desde el 1-1-2027 se cuenta desde el día siguiente a la **generación** del documento, hasta el sétimo día calendario (RS 48-2026) **[V]** [V6]. El envío de factura baja a 3 días; el emulador acepta 7. | Contar desde la fecha de generación/emisión; parámetros con vigencia. Avisar también que la baja solo procede si el documento no fue otorgado ni entregado. |
| 3 | **Tesorería agrupa por cuenta** y concatena números en la glosa. | Una línea por documento cancelado, con tercero, tipo, serie, número. Sin esto no se pueden generar Diario 5.1 ni Mayor 6.1. |
| 4 | Las líneas de asiento no guardan tercero ni documento. | Ampliar `JournalLineDraft` (ver `libros-electronicos.md`). Hacerlo antes de acumular datos: los asientos son de solo añadir. |
| 5 | **Compra de no almacenables: todo a 639.** Mezcla suministros, servicios, activos fijos y servicios básicos. | Cuenta por artículo/categoría: 63x o 65x; activo fijo a 33x contra 4654, no contra 42. |

### A2.2 Prioridad 2

El punto 6 está implementado **solo para empresas nuevas** (la plantilla crea 1212, 20111, 6011, 6111, 69121, 70121, 676, 772 y 776); las existentes conservan sus cuentas. La numeración de 69121 y 70121 sigue pendiente de confirmar por el contador.

| # | Dónde | Observación | Cambio |
|---|---|---|---|
| 6 | Ventas, notas, compras | Cuentas a nivel de subcuenta: 121, 201, 691, 701, 4011. | Divisionaria: 1212, 20111, 40111; costo de ventas local 6912 (69121) y ventas locales 7012 (70121) **[V]** (el texto del PCGE 2019 repite un código en el bloque de venta local: confirmar contra el catálogo). Mantener un plan consistente; es el que se declara en 5.3. |
| 7 | Ventas y compras | Una sola cuenta por tipo. | Mapear por tipo de existencia: 601/602/603/604, 20/24/25/26 con 611-614; producto terminado 702/692/21. |
| 8 | Nota de crédito | Siempre revierte 701/704. | Motivo anulación o error: revertir el ingreso. Devolución: **709**. Descuento o bonificación posterior: **741** **[V]** cuentas [A3]; la elección por motivo es **[JP]**. |
| 9 | Notas | Saldo del cliente puede quedar a favor en 1212. | Al cierre, reclasificar saldos acreedores a 122 **[JP]**. |
| 10 | Baja | El contra-asiento usa la fecha de hoy: si la baja se acepta en otro mes, el Diario y el RVIE (cero en el mes de emisión) no cuadran. | Fecha del original si el periodo está abierto, como en el rechazo **[JP]**. |
| 11 | Reversas de compras y pagos | Fecha de hoy fija. | Fecha elegible dentro de periodos abiertos; por defecto la del original si es anulación de un error de registro **[JP]**. |
| 12 | Recepción | 601 usa el importe y 611 el valor del kardex (costo unitario redondeado a 4 decimales): pueden diferir en céntimos, así que 20 no cuadra con la compra. | El kardex debe recibir el importe total, no el unitario redondeado; o registrar la diferencia en 611/201. |
| 13 | Factura de proveedor | No valida bancarización, detracción, destino del crédito fiscal, mes de anotación, tipo de documento del proveedor ni moneda. Los servicios no se devengan antes de la factura. | Ver A3. Devengo mensual de servicios recibidos sin factura contra 4211 **[JP]**. |
| 14 | Cobros y pagos | Sin ITF (641), comisiones (6391), cuenta puente de tarjetas, medio de pago SUNAT ni retención/detracción. | Ver A3. Cobro con tarjeta: cuenta por cobrar al adquirente (162/168 o puente) hasta el abono neto, comisión a 6391 con su IGV **[JP]**. |

### A2.3 Prioridad 3

- La fuente del parámetro `tax.igv_rate` dice «16% IGV + 2% IPM». En 2026 es 15.5% + 2.5% y en 2027 15% + 3% (Ley 32387); el total sigue en 18% **[V]** [A4]. Corregir el texto; el asiento no cambia.
- Recepción 601/4211 y 201/611, factura 4211 contra 4212, cobros 104 contra 1212 y pagos 4212 contra 104: **correctos en su estructura**.

### A2.4 Fuentes

- [A1] RCNC 002-2026-EF/30 (copia): https://ccplamb.org.pe/descargas/rcnc-2-2026-ef.pdf
- [A2] PCGE 2026: https://cdn.www.gob.pe/uploads/document/file/10567153/8559148-plan-contable-general-empresarial-pcge-2026(2).pdf
- [A3] PCGE 2019: https://cdn.www.gob.pe/uploads/document/file/315820/PCGE_2019.pdf
- [A4] Ley 32387: https://busquedas.elperuano.pe/dispositivo/EX/2410141-1

## A3. Pendientes: criterios implementables

Prioridad para una pyme: **P1** imprescindible, **P2** frecuente, **P3** según el giro. Montos en soles. Las cuentas son del PCGE 2019. Toda tasa y umbral va en parámetros con fecha de vigencia.

### A3.0 Reglas comunes

- Crédito fiscal: hoy se anota en el mes de emisión o pago del impuesto o en los 12 meses siguientes (Ley 29215). El DL 1669 acorta ese plazo, pero depende de una resolución de SUNAT que no se había publicado **[PC]** [B1]. Guardar `periodo_anotacion` aparte de la fecha de emisión.
- Destino del IGV de compras: gravadas (DG), gravadas y no gravadas (DGNG), no gravadas (DNG). El IGV sin crédito va al costo o gasto.

### A3.1 Notas de crédito y débito de proveedor; diferencias de precio (P1)

Reglas: la nota se registra con su propia serie y número, referida a la factura; reduce o aumenta el saldo por pagar y el crédito fiscal en el periodo de la nota **[PC]**.

| Caso | Debe | Haber |
|---|---|---|
| NC por devolución de mercadería ya facturada | 4212 total | 601 base; 40111 IGV |
| y salida de kardex | 6111 | 2011 |
| NC por descuento o rebaja, mercadería en stock | 4212 total | 601 base; 40111 IGV; además 6111 contra 2011 (ajuste solo de valor) |
| NC por descuento, mercadería ya vendida | igual en 4212/601/40111; además 6111 contra 69121 **[JP]** | |
| Descuento financiero por pronto pago | 4212 | 775; 40111 si la nota ajusta IGV |
| ND del proveedor (mayor precio) | 601 base; 40111 | 4212; además 2011 (o 69121 si se vendió) contra 6111 |
| ND por intereses | 673; 40111 | 4212 |
| Factura distinta de la recepción (antes de facturar) | saldar 4211 por lo recibido; diferencia a 601; 40111 | 4212; ajustar 2011/6111 según stock |

Devolución antes de facturar: reversa de la recepción (6111/2011 y 4211/601).
Datos: tipo 07/08, serie, número, fecha, motivo, factura modificada, base, IGV, moneda y tipo de cambio de la factura, si afecta stock. El kardex necesita un movimiento **de valor sin cantidad**.

### A3.2 Recibos por honorarios y retención de 4ta (P1)

- **[V]** Retención 8% del total del recibo cuando supera S/ 1,500 y quien paga es agente de retención; no procede si el emisor presenta constancia de suspensión [B2].
- **[PC]** La retención nace al pagar o acreditar; se declara en el PDT PLAME. En pagos parciales confirmar el criterio.
- Sin IGV. No dar crédito fiscal ni incluirlo en el RCE **[PC]**.

| Momento | Debe | Haber |
|---|---|---|
| Recepción del recibo | 63x (p. ej. 632) bruto | 424 bruto |
| Pago | 424 bruto | 104 neto; 40172 retención |
| Pago a SUNAT | 40172 | 104 |

Redondeo: la retención a 2 decimales por recibo **[PC]**.
Datos: DNI/RUC 10, serie y número (tipo 02), fecha de emisión y de pago, bruto, suspensión (número y vigencia), retención.

### A3.3 Boletas de compra y otros comprobantes (P1)

- Boleta (03), ticket sin derecho a crédito: **todo al costo o gasto**: Debe 63x/65x/601 total; Haber 4212. Sin 40111.
- Dan crédito fiscal, entre otros: factura (01), recibo de servicios públicos (14), DAM (50), documentos autorizados como los bancarios (13) **[PC]** caso por caso. Catálogo: Tabla 10 de SUNAT **[V]** [B3].
- El gasto con boleta solo es deducible en los supuestos y topes de la Ley del Impuesto a la Renta **[PC]**: marcar «no deducible» por documento.
- Liquidación de compra (04): el comprador retiene y paga el IGV; el crédito nace con el pago (RS 000047-2026) **[V]** [B4]. P3.

Datos: tipo (catálogo completo), da crédito sí/no, deducible sí/no, destino del IGV.

### A3.4 Importaciones, DAM/DUA (P3)

- **[V]** El crédito fiscal se sustenta con la DAM y la liquidación de cobranza o pago, y nace al pagar el IGV; se anota en el mes del pago o en los 12 siguientes [B5].
- Costo: precio, flete, seguro, derechos arancelarios y gastos hasta el almacén; el IGV recuperable no es costo (NIC 2) **[JP]**.

| Paso | Debe | Haber |
|---|---|---|
| Factura del exterior (transferido el control) | 601 | 4212 |
| Flete y seguro | 60911 / 60912 | 4212 |
| Derechos arancelarios | 60913 | 4015 |
| Mercadería en tránsito | 281 | 6111 |
| IGV e IPM de aduana | 40115 | 104 |
| Percepción de importación | 40113 | 104 |
| Ingreso al almacén | 2011 | 281 |

Datos: aduana (tabla 11), año y número de DAM, fecha de pago, FOB, flete, seguro, arancel, IGV, percepción, tipo de cambio, prorrateo por línea.

### A3.5 Anticipos (P2)

- **[V]** En venta de bienes, el cobro anticipado hace nacer el IGV por el monto percibido (Reglamento del IGV) [B6]. Emitir comprobante por cada anticipo.

| Paso | Debe | Haber |
|---|---|---|
| Comprobante de anticipo (cliente) | 1212 total | 122 base; 40111 |
| Cobro | 104 | 1212 |
| Factura final (valor total menos anticipo) | 122 base anticipada; 1212 saldo | 70 base total; 40111 solo del saldo |
| Anticipo a proveedor, con su factura | 422 base; 40111 | 4212 |
| Pago | 4212 | 104 |
| Factura final del proveedor (valor total menos anticipo) | 4211 o 601 base total; 40111 solo del saldo | 422 base anticipada; 4212 saldo |

Anticipo sin comprobante (depósito en garantía): 104 contra 122, o 422 contra 104, sin IGV; confirmar que no sea pago parcial **[PC]**.
Datos: pedido u orden, comprobante de anticipo, saldo por aplicar; el XML final debe referenciar el anticipo **[PC]** (estructura UBL).

### A3.6 Detracciones, SPOT (P1)

- **[V]** Servicios del Anexo 3, importe mayor a S/ 700: 12% (intermediación y tercerización, mantenimiento y reparación de muebles, otros servicios empresariales, demás servicios gravados, beneficio de minerales); 10% (arrendamiento de bienes, movimiento de carga, comisión mercantil, fabricación por encargo, transporte de personas); 4% (contratos de construcción) [B7].
- **[V]** Bienes del Anexo 2 con importe mayor a S/ 700 salvo ciertos numerales; tasas por bien entre 1.5% y 15%. Anexo 1 con reglas propias [B8].
- **[V]** Transporte de bienes por carretera: 4% sobre el mayor entre el importe y el valor referencial [B9]. Umbral S/ 400 (R.S. 073-2006, modificada por R.S. 081-2006). Código 027. Qué está implementado y qué falta confirmar: ADR 0017.
- **[PC]** El depósito se redondea a enteros; plazos de depósito; el crédito fiscal y la deducción exigen el depósito.

| Caso | Debe | Haber |
|---|---|---|
| Cobro de venta sujeta | 104 neto; 1042 detracción | 1212 total |
| Pago de impuestos con la cuenta de detracciones | 40111 u otra | 1042 |
| Compra: depósito | 4212 | 104 |
| Compra: pago al proveedor | 4212 neto | 104 |

Datos: código de bien o servicio (catálogo 54), tasa, importe, cuenta del Banco de la Nación del proveedor, número y fecha de constancia, leyenda en el XML. En moneda extranjera: venta SBS en la fecha de nacimiento del IGV o del depósito, lo que ocurra primero **[V]** [B10].

### A3.7 Retenciones y percepciones del IGV (P2 si se designa como agente o se opera con agentes)

- **[V]** Retención: 3% del precio con IGV, sobre cada pago; no se retiene hasta S/ 700 ni en operaciones exoneradas o inafectas [B11]. No concurre con detracción **[PC]**.
- **[V]** Percepción en venta interna: 2% del precio con tributos (0.5% si el cliente es agente de percepción y el comprobante da crédito), bienes del Apéndice 1 de la Ley 29173 [B12].

| Caso | Debe | Haber |
|---|---|---|
| Cobro a un agente de retención | 104 neto; 40114 | 1212 |
| Pago siendo agente de retención | 4212 | 104 neto; 40114 |
| Cobro siendo agente de percepción | 104 | 1212; 40113 percepción |
| Pago a un agente de percepción | 4212; 40113 | 104 |

Datos: padrón de agentes (marca por tercero con vigencia), comprobante de retención o percepción (serie, número, fecha), tasa, importe.

### A3.8 Bancarización (P1)

- **[V]** Desde S/ 2,000 o US$ 500 se debe usar un medio de pago; sin él no hay deducción de gasto o costo ni crédito fiscal [B13]. Se evalúa el total de la obligación aunque se pague en partes **[PC]**.
- Sin asiento. Regla: advertir o bloquear pago en efectivo sobre el umbral; si se registra, marcar el documento «sin crédito, no deducible» y mover el IGV al gasto (641 u otra) **[JP]**.
- Datos: medio de pago (Tabla 1 SUNAT), número de operación, entidad financiera.

### A3.9 Moneda extranjera (P2)

- **[V]** IGV: tipo de cambio **promedio ponderado venta** publicado por la SBS en la fecha en que nace la obligación [B6][B10].
- **[V]** Cierre (Impuesto a la Renta): activos a **compra**, pasivos a **venta**, a la fecha del balance; si no hay publicación, la última anterior [B14].
- **[JP]** Registrar la operación a la venta del día (la misma del IGV); contablemente, NIC 21 pide el tipo spot. El contador confirma.
- Notas: tipo de cambio del documento modificado (así lo exige el RVIE) **[V]**.
- Anticipos son partidas no monetarias: no se revalúan **[JP]**. Existencias y activo fijo tampoco.

| Caso | Debe | Haber |
|---|---|---|
| Cobro con ganancia | 104 (al cambio del día) | 1212 (valor en libros); 776 |
| Cobro con pérdida | 104; 676 | 1212 |
| Pago con ganancia | 4212 (libros) | 104; 776 |
| Pago con pérdida | 4212; 676 | 104 |
| Ajuste de cierre | 1212 o 104 contra 776, o 676 contra 4212, según el signo | |

Redondeo: convertir el total y cada línea a 2 decimales y llevar la diferencia de céntimos a la línea del tercero. Datos: moneda, tipo de cambio, fecha y fuente (tabla diaria SBS compra/venta), saldo en moneda de origen y en soles. Hoy `foreign_currency` y `foreign_amount` existen en la línea, pero no los documentos ni los saldos.

### A3.10 Flete como costo (P2)

- Flete de compra: parte del costo (NIC 2) **[JP]**. 60911 y 40111 contra 4212; 2011 contra 6111. Prorrateo por valor (alternativa: peso). La parte de mercadería ya vendida va a 69121.
- Flete de venta: gasto, 63111 (o 6311).
- Si el servicio está sujeto a detracción, aplicar A3.6.
- Datos: documentos de compra o recepciones a los que se asigna y base de prorrateo. Requiere ajuste de valor en el kardex.

### A3.11 Asientos de destino, clase 9 y 79 (P3)

- **[PC]** El elemento 9 es contabilidad analítica; confirmar si la empresa está obligada a usarlo.
- Al registrar gastos por naturaleza (62, 63, 64, 65, 67, 68): Debe 94 (administración) / 95 (ventas) / 97 (financieros); Haber 791. No aplica a 60, 61 ni 69.
- Datos: regla cuenta o centro de costo a destino, con porcentajes que sumen 100. Puede generarse por lote mensual, con el mismo periodo.

### A3.12 Saldos iniciales (P1, previo a producción)

- Un asiento de apertura a la fecha de corte, correlativo `A` en el Diario.
- Bancos y caja: 10x por cuenta; en dólares con importe de origen. Partidas no conciliadas, una por una.
- Cuentas por cobrar y pagar: **un saldo por documento** (tipo, serie, número, emisión, vencimiento, moneda, tipo de cambio, saldo). Crea saldos abiertos sin generar venta, IGV ni stock, y **no** va a RVIE/RCE.
- La suma del detalle debe igualar la cuenta de control; contrapartida: cuenta puente de apertura que debe quedar en cero al cargar todo el balance (resultados acumulados en 591) **[JP]**.
- Inventario: operación tipo 16 «saldo inicial» (Tabla 12) **[V]** [B3].

### A3.13 Fuentes de A3

- [B1] https://www.grantthornton.pe/Perspectivas/articulos-2026/dl-1669-e-igv-esta-vigente--alerta-tributaria/ (secundaria)
- [B2] https://orientacion.sunat.gob.pe/3064-02-calculo-del-impuesto-por-rentas-de-cuarta-categoria y https://personas.sunat.gob.pe/trabajador-independiente/suspension-retenciones
- [B3] https://www.sunat.gob.pe/legislacion/superin/2006/234_tablas.xls
- [B4] https://www.sunat.gob.pe/legislacion/superin/2026/000047-2026.pdf
- [B5] https://orientacion.sunat.gob.pe/3111-06-credito-fiscal y https://www.sunat.gob.pe/legislacion/igv/regla/cap9.htm
- [B6] Reglamento del IGV (copia del Congreso, puede estar desactualizada): https://www2.congreso.gob.pe/sicr/cendocbib/con5_uibd.nsf/245019EA7FB96099052581B4006ECD5E/$FILE/Reglamento_IGV-ISC.pdf
- [B7] https://orientacion.sunat.gob.pe/3142-03-en-la-prestacion-de-servicios-empresas
- [B8] https://orientacion.sunat.gob.pe/3141-02-en-la-venta-de-bienes-empresas
- [B9] https://orientacion.sunat.gob.pe/detracciones-en-el-transporte-de-bienes-por-via-terrestre
- [B10] https://www.sunat.gob.pe/legislacion/oficios/2016/informe-oficios/i118-2016.pdf
- [B11] https://emprender.sunat.gob.pe/principales-impuestos/impuesto-general-las-ventas-igv/regimen-retencion-igv
- [B12] https://orientacion.sunat.gob.pe/02-regimen-de-percepciones-venta-interna
- [B13] https://emprender.sunat.gob.pe/comprobantes-libros/comprobantes-pago/bancarizacion
- [B14] Reglamento de la Ley del IR, art. 34: https://www.sunat.gob.pe/legislacion/renta/regla/cap9.pdf
