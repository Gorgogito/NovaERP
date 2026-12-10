# Libros y registros electrónicos: criterios para NovaERP

Fecha de elaboración y de consulta: **2026-12-10**. **No sustituye la revisión de un contador responsable.** Marcas: **[V]** verificado (fuente entre corchetes), **[PC]** por confirmar, **[JP]** juicio profesional.

## 1. Estado vigente: SIRE frente a PLE

| Libro | Dónde se lleva hoy |
|---|---|
| Registro de Ventas e Ingresos | **SIRE (RVIE)** para todos los obligados |
| Registro de Compras | **SIRE (RCE)** para todos los obligados |
| Libro Diario, Mayor, Inventarios y demás | PLE, o físico / hojas sueltas, según obligación |
| PLE 8.x y 14.x | Solo periodos anteriores a la incorporación al SIRE |

- **[V]** Desde el 1-6-2026, quien esté obligado a llevar los registros de ventas y compras debe usar el SIRE, desde que nace la obligación (RS 000075-2026) [F1].
- **[V]** Los principales contribuyentes con ingresos netos 2024 mayores a 2,300 UIT pasaron al periodo octubre de 2026; los demás que no estaban en el anexo 7 pudieron seguir en PLE o Portal solo hasta el periodo septiembre de 2026 (RS 000125-2026) [F2]. Hoy no se generan 8.1 ni 14.1 para periodos corrientes.

### 1.1 Obligados según régimen e ingresos

| Ingresos brutos del año anterior | Libros mínimos |
|---|---|
| Hasta 300 UIT (Régimen General o MYPE Tributario) | RV, RC, Libro Diario de formato simplificado **[V]** [F3][F4] |
| Más de 300 hasta 500 UIT | RV, RC, Diario, Mayor **[PC]** |
| Más de 500 hasta 1,700 UIT | Anteriores más Inventarios y Balances **[PC]** |
| Más de 1,700 UIT | Contabilidad completa: Caja y Bancos, Inventarios y Balances, Diario, Mayor, Compras, Ventas y, si corresponde, activos fijos, costos, inventario permanente y retenciones **[V]** [F3][F5] |
| RER | RV y RC **[PC]**. Nuevo RUS: ninguno **[PC]** |

- **[V]** UIT 2026: S/ 5,500 (DS 301-2025-EF) [F6]. La de 2027 no la encontré.
- **[V]** Inventarios (art. 35 del Reglamento de la LIR), según ingresos del año anterior en UIT del año en curso: más de 1,500: sistema de costos, inventario en unidades **y valorizado** (13.1); de 500 a 1,500: solo unidades físicas (12.1); menos de 500: inventario físico anual [F7]. Una pyme típica no está obligada a 13.1.
- **Electrónico:** según las preguntas frecuentes de SUNAT, el Diario y el Mayor **electrónicos** solo son obligatorios para principales contribuyentes (los demás, voluntariamente) **[PC]**: la página puede estar desactualizada [F8]. Una pyme no PRICO puede llevarlos en hojas sueltas legalizadas; NovaERP debe poder emitir ambos.

### 1.2 Plazos

- **[PC]** RVIE y RCE: se generan por periodo mensual según el cronograma anual de SUNAT (último dígito del RUC). Cargar el cronograma como parámetro.
- **[V]** Diario, Diario simplificado y Mayor: atraso máximo de tres meses desde el primer día hábil del mes siguiente a las operaciones, con reglas especiales para quien presenta el formulario 0625 (RS 257-2025, vigente desde el 1-8-2025) [F9].
- **[PC]** Inventario permanente: unidades físicas 1 mes, valorizado 3 meses (anexo 2 de la RS 234-2006).
- **[PC]** PLE de principales contribuyentes: cronograma anual propio.

## 2. Reglas comunes de los archivos PLE

- **[V]** Texto plano, campos separados por `|`; el texto no puede contener `|`, `/` ni `\`; negativos como `-#.##`; ninguna fecha posterior al periodo [F10].
- **[PC]** Codificación y fin de línea: la estructura oficial no los fija. **[JP]** Windows-1252 y CRLF, configurables; terminar cada línea con `|`; validar con el programa PLE antes de producción.
- **[V]** Nombre [F10]: `LE` + RUC(11) + AAAA + MM + DD + código de libro(6) + CC(2) + O + I + M + G + `.TXT`. En libros mensuales DD=`00`, CC=`00`.
  - O: `0` cierre de operaciones o baja del RUC, `1` empresa operativa, `2` cierre del libro. I: `1` con información, `0` sin información. M: `1` soles, `2` dólares. G: `1`.

| Libro | Nombre (ejemplo con soles y datos) |
|---|---|
| 5.1 Diario | `LE2010000000120261100050100001111.TXT` |
| 5.3 Plan de cuentas | `LE2010000000120261100050300001111.TXT` |
| 6.1 Mayor | `LE2010000000120261100060100001111.TXT` |
| 12.1 Inventario en unidades | `LE2010000000120261100120100001111.TXT` |
| 13.1 Inventario valorizado | `LE2010000000120261100130100001111.TXT` |

- **[V]** Un libro sin movimiento se genera vacío con I=`0` [F8].
- **[V]** CUO: identificador de la operación; el correlativo empieza con `A` (apertura), `M` (movimiento del mes) o `C` (cierre) [F10].
- **[V]** Estado: `1` anotación del periodo; `8` operación de un periodo anterior no anotada; `9` corrección de una anotación anterior. Con `8` va el CUO del periodo omitido; con `9`, el CUO original [F10].
- Un periodo ya enviado no se regenera con cambios: se corrige con estados 8 y 9. NovaERP debe guardar lo enviado (archivo, hash, constancia) **[JP]**.

## 3. Libro Diario 5.1 y Mayor 6.1 (misma estructura) [F10] **[V]**

«Origen» es la fuente en NovaERP; **FALTA** indica dato que hoy no se captura.

| # | Campo | Formato y longitud | Oblig. | Validación | Origen |
|---|---|---|---|---|---|
| 1 | Periodo | N 8, `AAAAMM00` | Sí | | `journal_entries.year, month` |
| 2 | CUO | texto hasta 40 | Sí | Igual para todas las líneas de la operación | `journal_entries.number` (estable) **[JP]** |
| 3 | Correlativo del asiento | 2 a 10, inicia A/M/C | Sí | Único dentro del CUO | `M` + `journal_lines.line_no`. **FALTA** tipo de asiento (apertura, cierre) |
| 4 | Cuenta contable | N hasta 24 | Sí | Al nivel máximo usado; existe en 5.3 | `journal_lines.account_code` |
| 5 | Unidad de operación | hasta 24 | No | | vacío |
| 6 | Centro de costos | hasta 24 | No | | **FALTA** |
| 7 | Moneda de origen | 3 | Sí | Tabla 4 en la estructura **[PC]** confirmar si exige ISO (PEN, USD) en la versión vigente | `foreign_currency` o soles |
| 8 | Tipo doc. identidad del emisor | 1 | No | Tabla 2 | **FALTA** en la línea |
| 9 | Número doc. identidad | hasta 15 | No | RUC 11 con dígito verificador; DNI 8 | **FALTA** en la línea |
| 10 | Tipo de comprobante | 2 | Sí | Tabla 10; `00` otros | **FALTA** estructurado (hoy en `source_type`/glosa) |
| 11 | Serie | hasta 20 | No | 01: `F###`/`E001`; 03: `B###`/`EB01`; 50: código de aduana | **FALTA**; ventas: partir `number` |
| 12 | Número del comprobante o de operación | hasta 20 | Sí | 01, 03: hasta 8 dígitos | **FALTA**; usar número interno si no hay comprobante |
| 13 | Fecha contable | DD/MM/AAAA | No | ≤ periodo | `entry_date` |
| 14 | Fecha de vencimiento | DD/MM/AAAA | No | | `due_date` del documento. **FALTA** en la línea |
| 15 | Fecha de la operación o emisión | DD/MM/AAAA | Sí | ≤ periodo | `issue_date` del documento; si no, `entry_date` |
| 16 | Glosa | hasta 200 | Sí | Sin `\|`, `/`, `\` | `journal_lines.description` o `journal_entries.description` |
| 17 | Glosa referencial | hasta 200 | No | | vacío |
| 18 | Debe | 12 enteros y 2 decimales | Sí | `0.00` si no aplica; excluyente con Haber | `debit` |
| 19 | Haber | igual | Sí | Suma Debe = suma Haber (estado 1) | `credit` |
| 20 | Dato estructurado | hasta 92 | Condicional | `código de libro&campo1&campo2&campo3` del registro de ventas (`140100`) o compras (`080100`/`080200`); obligatorio si el asiento no es consolidado | **FALTA** enlace con el registro. Con SIRE, confirmar qué exige hoy el PLE **[PC]** |
| 21 | Estado | 1 | Sí | 1, 8, 9 | **FALTA** control de envíos |

Los campos 22 a 44 son de libre uso: omitirlos con sus separadores.

Notas de implementación:
- Una línea por documento y tercero: **no agrupar** (hoy cobros y pagos agrupan por cuenta).
- Glosas generadas contienen caracteres prohibidos posibles (nombre del cliente, motivo): sanear al exportar.
- Un comprobante rechazado o anulado aparece con su asiento y su contra-asiento, ambos con estado 1; no se borran.
- Mayor 6.1: mismas filas, ordenadas por cuenta y fecha.

## 4. Detalle del plan contable 5.3 [F10] **[V]**

| # | Campo | Formato | Oblig. | Origen |
|---|---|---|---|---|
| 1 | Periodo | `AAAAMMDD` | Sí | fecha de generación del periodo |
| 2 | Cuenta | 3 dígitos hasta el máximo usado (≤24) | Sí | `accounting.accounts.code` (excluir elementos de 2 dígitos) |
| 3 | Descripción | hasta 100 | Sí | `accounts.name` |
| 4 | Código del plan | 2, tabla 17 | Sí | **FALTA** parámetro (PCGE: `01` **[PC]**) |
| 5 | Descripción del plan | texto | Si el código es `99` | vacío |
| 6 | Cuenta corporativa | hasta 24 | No | vacío |
| 7 | Descripción corporativa | texto | Si hay campo 6 | vacío |
| 8 | Estado | 1, 8, 9 | Sí | `1` |

Obligatorio en enero o en la primera generación; los demás meses solo si hubo cambios (archivo vacío si no).

## 5. Registro de ventas: SIRE RVIE (reemplazo de propuesta)

NovaERP no «lleva» el registro: SUNAT propone y el contribuyente acepta, complementa o reemplaza. NovaERP debe (a) conciliar la propuesta con sus comprobantes y (b) generar el archivo de reemplazo.

- **[V]** `.txt` separado por `|`, negativos `-#.##`, texto sin `|`, `/`, `\` [F11]. Compresión zip y codificación **[PC]**.
- **[V]** Nombre [F11]: `LE`+RUC+`AAAAMM`+`00`+`140400`+CC+O+I+M+`2`+`.TXT`; CC `01` aceptación, `02` reemplazo (`LERRRRRRRRRRRAAAAMM0014040002OIM2.TXT`), `03` ajustes posteriores (con sufijo), `04`/`05` ajustes de periodos anteriores.
- **[V]** CAR: RUC emisor(11) + tipo(2) + serie(4) + número(10), con ceros a la izquierda. En reemplazo el campo va vacío.

Estructura (RS 000138-2023, anexo III) [F12] **[V]**. Importes: hasta 12 enteros y 2 decimales.

| # | Campo | Formato / regla | Origen |
|---|---|---|---|
| 1 | RUC del generador | N 11 | `einvoicing.issuer.ruc` |
| 2 | Razón social | ≤1500 | `issuer.legal_name` |
| 3 | Periodo | `AAAAMM` | de la fecha de emisión |
| 4 | CAR | vacío | |
| 5 | Fecha de emisión | DD/MM/AAAA | `issue_date` |
| 6 | Fecha de vencimiento o pago | obligatorio si tipo 14 | `invoices.due_date` |
| 7 | Tipo de comprobante | 2 | `doc_type_code` |
| 8 | Serie | ≤20 | de `number` o `einvoicing.documents.series` |
| 9 | Número (o inicial) | ≤20 | `documents.number` |
| 10 | Número final | solo tipos 00, 03, 12, 13, 18, 87, 88 (consolidado; boletas desde S/ 700 van detalladas) | no consolidar: vacío |
| 11 | Tipo doc. identidad del cliente | 1; opcional p. ej. boleta menor a S/ 700 | `partner_doc_type` |
| 12 | Número de documento | ≤15 | `partner_doc_number` |
| 13 | Nombre o razón social | ≤1500 | `partner_name` |
| 14 | Valor de exportación | 0.00 | **FALTA** exportación |
| 15 | Base imponible gravada | NC negativa si el documento modificado es del mismo periodo | `taxable` |
| 16 | Descuento de la base | NC sobre periodos anteriores, negativo | `notes.taxable` según periodo |
| 17 | IGV / IPM | | `igv` |
| 18 | Descuento de IGV / IPM | igual que 16 | `notes.igv` |
| 19 | Exonerado | | `exempt` |
| 20 | Inafecto | | `unaffected` |
| 21 | ISC | 0.00 | **FALTA** |
| 22 | Base IVAP | 0.00 | **FALTA** |
| 23 | IVAP | 0.00 | **FALTA** |
| 24 | ICBPER | obligatorio en tipos 01, 03, 07, 08, 12; `0.00` | **FALTA** |
| 25 | Otros tributos y cargos | | **FALTA** |
| 26 | Importe total | | `total` |
| 27 | Moneda | ISO 4217 | `PEN` fijo; **FALTA** en el documento |
| 28 | Tipo de cambio | `#.###`, si no es PEN | **FALTA** |
| 29 | Fecha del documento modificado | notas | `invoices.issue_date` |
| 30 | Tipo del modificado | | `invoices.doc_type_code` |
| 31 | Serie del modificado | | de `invoices.number` |
| 32 | Número del modificado | | de `invoices.number` |
| 33 | Identificador de proyecto o contrato | ≤50 | **FALTA** (opcional) |

Los campos 34 a 40 (tipo de nota, estado, valor de gratuitas, tipo de operación, inconsistencias y usos de SUNAT) los completa SUNAT; los 41 a 57 son de libre uso. Revisar en el anexo si en el reemplazo se dejan vacíos con sus separadores **[PC]**.

Validaciones y casos:
- **[V]** Baja aceptada: se anota en cero. **Rechazado: no se anota** (no es comprobante; el número se inutiliza) [F11][F12].
- Incluir solo comprobantes aceptados. `pending` o `send_error` bloquean la generación **[JP]**.
- Boletas informadas por resumen: usar el comprobante individual.
- **[V]** El tipo de cambio de la propuesta es venta de la fecha de emisión; en notas, el de la fecha del documento modificado.
- Anticipos y gratuitas: sin soporte hoy.
- Fecha de operación distinta de la emisión (rechazo reemitido en otro mes): ver A1.6 del documento de criterios.

## 6. Registro de compras: SIRE RCE (reemplazo de propuesta)

- **[V]** Nombre [F13]: `LERRRRRRRRRRRAAAAMM0008040002OIM2.TXT` (CC `01` aceptación, `02` reemplazo, `03` ajustes). No domiciliados: archivo aparte (080500).
- Estructura del anexo 11 de la RS 000040-2022 **[V]** [F13]; modificaciones posteriores **[PC]**.

| # | Campo | Formato / regla | Origen |
|---|---|---|---|
| 1 | RUC | N 11 | `issuer.ruc` |
| 2 | Razón social | | `issuer.legal_name` |
| 3 | Periodo | `AAAAMM` (el de anotación) | `purchasing.invoices.posting_date` |
| 4 | CAR | vacío | |
| 5 | Fecha de emisión | DD/MM/AAAA | `issue_date` |
| 6 | Vencimiento o pago | obligatorio en 14, 46, 50 a 54 | `due_date` |
| 7 | Tipo de comprobante | 2; no 91, 97, 98 | `doc_type_code` (hoy solo 01 y 14) |
| 8 | Serie o código de aduana | | `series`; aduana **FALTA** |
| 9 | Año de la DAM | tipos 50 a 54 | **FALTA** |
| 10 | Número (o inicial) | | `doc_number` |
| 11 | Número final | consolidado | vacío |
| 12 | Tipo doc. del proveedor | 1 | **FALTA** en la factura (está en la orden y en el maestro) |
| 13 | Número de documento | | `partner_doc_number` |
| 14 | Nombre o razón social | | `partner_name` |
| 15 | Base, destino gravado (DG) | | `taxable` (hoy se asume DG) |
| 16 | IGV DG | | `igv` |
| 17 / 18 | Base e IGV destino mixto (DGNG) | | **FALTA** destino del crédito |
| 19 / 20 | Base e IGV destino no gravado (DNG) | | **FALTA** |
| 21 | Valor de adquisiciones no gravadas | | `exempt + unaffected` |
| 22 | ISC | | **FALTA** |
| 23 | ICBPER | | **FALTA** |
| 24 | Otros tributos y cargos | | **FALTA** |
| 25 | Importe total | | `total` |
| 26 | Moneda | ISO 4217 | **FALTA** |
| 27 | Tipo de cambio | `#.###` | **FALTA** |
| 28 a 30 | Fecha, tipo y serie del documento modificado | notas | **FALTA** (no hay notas de proveedor) |
| 31 | Código de aduana DAM/DSI | | **FALTA** |
| 32 | Número del documento modificado | | **FALTA** |
| 33 | Clasificación de bienes y servicios | solo ingresos mayores a 1,500 UIT, valores 1 a 5 | **FALTA** |
| 34 | Identificador de proyecto | | opcional |
| 35 | Porcentaje de participación | consorcios | no aplica |
| 36 | Beneficio Ley 31053 | | no aplica |
| 37 | CAR del documento a modificar | vacío en reemplazo | |

Los campos 38 a 41 los completa SUNAT; 42 a 80 son de libre uso.

Reglas: solo comprobantes electrónicos aceptados; no anotar bajas, revertidos ni anulados con NC de tipo 02; en servicios públicos el crédito se ejerce desde el vencimiento o el pago **[V]** [F13]. Excluir facturas con `reversed_at`. Los recibos por honorarios no se incluyen **[PC]**.

## 7. Inventario permanente 12.1 y 13.1 (solo si está obligado) [F10] **[V]**

Campos comunes 1 a 16:

| # | Campo | Formato / regla | Origen |
|---|---|---|---|
| 1 | Periodo | `AAAAMM00` | `ledger.movement_date` |
| 2 | CUO | el mismo del Diario | asiento del documento; **FALTA** enlace movimiento-asiento directo |
| 3 | Correlativo | A/M/C | de `ledger.line_no` |
| 4 | Establecimiento anexo | ≤7; código de 4 dígitos del RUC; 9999 si es de tercero | **FALTA** en `warehouses` |
| 5 | Catálogo utilizado | 1, tabla 13 | **FALTA** parámetro |
| 6 | Tipo de existencia | 2, tabla 5 (01 mercadería, 02 producto terminado, 03 materias primas, 04 envases, 05 suministros, 99) | **FALTA** en `items` |
| 7 | Código propio | ≤24 | `items.code` (admite 30: **limitar o transformar**) |
| 8 | Catálogo UNSPSC/GTIN | condicional | **FALTA** |
| 9 | Código UNSPSC/GTIN | ≤128; obligatorio en bienes consignados en comprobantes electrónicos | **FALTA** |
| 10 | Fecha del documento | DD/MM/AAAA | `movement_date` |
| 11 | Tipo de documento | 2, tabla 10; no `00` en operaciones 01 a 06 | comprobante o guía enlazada; en recepciones **FALTA** guía estructurada (`receipts.reference` es texto) |
| 12 | Serie | `0` si no hay | idem |
| 13 | Número | `0` si no hay | idem |
| 14 | Tipo de operación | 2, tabla 12 | ver mapeo |
| 15 | Descripción | ≤80 | `items.name` |
| 16 | Unidad de medida | ≤3, tabla 6 (01 kg, 07 unidades, 08 litros, 12 cajas, 15 metros, 99) | **FALTA** mapeo de `uoms.code` |

12.1: 17 entradas (12 enteros, 2 decimales; la primera fila es el saldo inicial) y 18 salidas (negativo o `0.00`), excluyentes; 19 estado (1, 8, 9). El kardex usa 4 decimales de cantidad: definir redondeo sin romper el saldo **[PC]**.

13.1:

| # | Campo | Origen |
|---|---|---|
| 17 | Método de valuación (tabla 14) | promedio ponderado |
| 18, 19, 20 | Entrada: cantidad (12.8), costo unitario (12.8), costo total (20.2) | `ledger.qty_delta`, `unit_cost`, `value_delta` positivos |
| 21, 22, 23 | Salida: cantidad (negativa), costo unitario, costo total | negativos |
| 24, 25, 26 | Saldo: cantidad, costo unitario, total (12.2) | `balance_qty`, `balance_value / balance_qty`, `balance_value` |
| 27 | Estado | 1, 8, 9 |

El saldo del libro es por establecimiento, artículo; confirmar si `ledger.balance_qty` es por almacén y consolidar cuando varios almacenes comparten establecimiento **[JP]**.

Mapeo de tipo de operación **[JP]**: salida por venta 01; recepción de compra 02; devolución de cliente (NC) 05; devolución a proveedor 06; transferencia 11; merma 13; desmedro 14; saldo inicial 16; ajustes 99. Reversiones: la operación inversa con el documento que las origina, o 99.

El enlace de la salida por venta con la factura se hace por `sales.invoices.inventory_movement_id` (el `source_ref` del movimiento guarda el número de pedido).

## 8. Datos que faltan capturar (orden de trabajo)

1. **Línea de asiento:** tipo y número de documento del tercero; tipo, serie y número de comprobante; fechas de emisión y vencimiento; moneda y tipo de cambio; referencia al documento de origen (para el campo 20). Los asientos son de solo añadir: hacerlo antes de producción.
2. **Asiento:** tipo apertura, movimiento, cierre.
3. **Control de envíos:** libro, periodo, archivo, hash, constancia SUNAT, estado 8/9.
4. **Compras:** tipo de documento del proveedor, destino del crédito, periodo de anotación, moneda, tipo de cambio, documento modificado, DAM.
5. **Ventas:** moneda, tipo de cambio, ICBPER, ISC, fecha de operación.
6. **Maestros:** tipo de existencia, unidad SUNAT, UNSPSC/GTIN, código de establecimiento del almacén, plan contable (tabla 17), catálogo (tabla 13), cuentas a nivel de divisionaria.

## 9. Fuentes

- [F1] RS 000075-2026: https://www.sunat.gob.pe/legislacion/superin/2026/000075-2026.pdf
- [F2] RS 000125-2026: https://www.sunat.gob.pe/legislacion/superin/2026/000125-2026.pdf
- [F3] LIR, art. 65: https://www.sunat.gob.pe/legislacion/renta/ley/capix.pdf
- [F4] RS 257-2025, considerandos (incluye art. 11 del DL 1269): https://www.sunat.gob.pe/legislacion/superin/2025/000257-2025.pdf
- [F5] RS 234-2006, art. 12: https://www.sunat.gob.pe/legislacion/superin/2006/234.htm
- [F6] https://busquedas.elperuano.pe/dispositivo/NL/2469116-1
- [F7] Reglamento LIR, art. 35: https://www.sunat.gob.pe/legislacion/renta/regla/cap9.pdf
- [F8] https://orientacion.sunat.gob.pe/preguntas-frecuentes-libros-y-registros
- [F9] https://www.sunat.gob.pe/legislacion/superin/2025/000257-2025.pdf
- [F10] Estructuras del PLE (anexo 2 de la RS 286-2009; la versión descargada es de alrededor de 2019-2021: confirmar que sea la última): https://cdn.www.gob.pe/uploads/document/file/1763321/Estructura%20del%20PLE.xls ; tablas: https://www.sunat.gob.pe/legislacion/superin/2006/234_tablas.xls
- [F11] RS 112-2021, anexo 1: https://www.sunat.gob.pe/legislacion/superin/2021/anexo-112-2021.pdf
- [F12] RS 000138-2023, anexos II y III: https://www.sunat.gob.pe/legislacion/superin/2023/anexoII-000138-2023.pdf y https://www.sunat.gob.pe/legislacion/superin/2023/anexoIII-000138-2023.pdf
- [F13] RS 000040-2022, anexos: https://www.sunat.gob.pe/legislacion/superin/2022/anexo-040-2022.pdf
