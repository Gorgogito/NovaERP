# Catálogos SUNAT verificados

Fuente: [Anexo N.° 8 – Catálogo de códigos, anexo E de la Resolución de Superintendencia 245-2017/SUNAT](https://www.sunat.gob.pe/legislacion/superin/2017/anexoE-245-2017.pdf), leído directamente (texto extraído del PDF).
**Limitación:** es la versión de 2017. SUNAT ha modificado el anexo después (hay versiones de 2019, 2022, 2023 y 2026); antes de producción hay que contrastar con la versión vigente y con la guía XML UBL 2.1 del OSE elegido.

## Confirmado contra la fuente
| Catálogo | Contenido relevante |
|---|---|
| 01 Tipo de documento | 01 Factura · 03 Boleta de venta · 07 Nota de crédito · 08 Nota de débito · 09 Guía de remisión remitente · 31 Guía de remisión transportista |
| 05 Tipos de tributo | 1000 IGV (VAT/S) · 2000 ISC · 9995 Exportación (FRE/G) · 9996 Gratuito (FRE/Z) · 9997 Exonerado (VAT/E) · 9998 Inafecto (FRE/O) · 9999 Otros |
| 06 Documento de identidad | 0 Doc. trib. no domiciliado sin RUC · 1 DNI · 4 Carné de extranjería · 6 RUC · 7 Pasaporte · A Cédula diplomática · B Doc. ident. país de residencia (no domiciliado) · C TIN · D IN |
| 07 Afectación del IGV | Gravado: 10 onerosa, 11 premio, 12 donación, 13 retiro, 14 publicidad, 15 bonificaciones, 16 entrega a trabajadores, 17 IVAP · Exonerado: 20 onerosa, 21 transferencia gratuita · Inafecto: 30 onerosa, 31 bonificación, 32 retiro, 33 muestras médicas, 34 convenio colectivo, 35 premio, 36 publicidad · 40 Exportación |
| 09 Nota de crédito | 01 Anulación de la operación · 02 Anulación por error en el RUC · 03 Corrección por error en la descripción · 04 Descuento global · 05 Descuento por ítem · 06 Devolución total · 07 Devolución por ítem · 08 Bonificación (hay más; ver anexo) |

## Correspondencia con NovaERP
- Afectación del artículo: `taxed` → **10**, `exempt` → **20**, `unaffected` → **30** (operaciones onerosas). Tributo: 1000 / 9997 / 9998.
- Tipos de documento de identidad de socios: los códigos 0, 1, 4, 6, 7, A coinciden con la fuente. Faltan B, C y D (no domiciliados), que no se soportan todavía.
- Factura = 01, boleta = 03.

## Verificado en la segunda pasada (fuentes primarias de SUNAT)
Fuentes leídas (texto extraído de los PDF oficiales):
- [Anexo 1 «Factura electrónica», R.S. 123-2022/SUNAT](https://www.sunat.gob.pe/legislacion/superin/2022/anexo-123-2022.pdf) y [Anexos B, C y D de la R.S. 245-2017/SUNAT](https://www.sunat.gob.pe/legislacion/superin/2017/anexoB,C,D-245-2017.pdf): requisitos y validaciones de la factura.
- [Anexo de la R.S. 026-2021/SUNAT](https://www.sunat.gob.pe/legislacion/superin/2021/anexo-026-2021.pdf) y [R.S. 000032-2024/SUNAT](https://www.sunat.gob.pe/legislacion/superin/2024/anexo-000032-2024.pdf): series de notas de crédito/débito.
- [Anexo de la R.S. 000005-2023/SUNAT](https://www.sunat.gob.pe/legislacion/superin/2023/anexo-000005-2023.pdf): catálogo 51 (tipo de operación).
- [Manual del programador, setiembre 2016](http://contenido.app.sunat.gob.pe/insc/ComprobantesDePago+Electronicos/manual-programador-setiembre-2016.pdf): protocolo de envío, nombres de archivo, firma y CDR.

### Reglas confirmadas
- **Serie de la factura:** alfanumérica de **4 caracteres, el primero es la letra F** (ejemplo F001). **Correlativo:** hasta **8 caracteres**, se inicia en 1. Boletas: serie que inicia con **B**. Notas de crédito/débito: inician con F si modifican una factura y con B si modifican una boleta.
- **Tipo de operación (catálogo 51):** `0101` Venta interna (factura y boleta). Otros: 0112, 0200, 0201… (exportación), 1001, 1002, 1003, 1004, 2001, 2100…
- **Importes de la factura (campos 20–48):** valor unitario por ítem (sin IGV) · precio de venta unitario (con IGV) · afectación del IGV por ítem (cat. 07) · valor de venta por ítem = valor unitario × cantidad menos descuentos del ítem · total valor de venta de operaciones gravadas / inafectas / exoneradas · sumatoria de IGV · **total valor de venta** = suma de gravadas + inafectas + exoneradas (+ exportación + gratuitas) · **subtotal** = total valor de venta + IGV + otros tributos · **importe total** = subtotal ± otros cargos/descuentos. Debe existir información en al menos uno de los campos de totales por tipo de operación.
- **Forma de pago:** «Contado» si se paga el mismo día de emisión; «Crédito» si se paga total o parcialmente después.
- **Código de establecimiento anexo:** `0000` si no se informa uno registrado en SUNAT.
- **Adquirente:** tipo de documento `6` (RUC) salvo excepciones de la norma; con tipo de operación `0112` pueden ser RUC o DNI.
- **Nombre de archivo:** `RUC-TT-SSSS-CCCCCCCC.XML` y el mismo con `.ZIP` (p. ej. `20100066603-01-F001-00000001.ZIP`); el correlativo puede ir con o sin ceros a la izquierda. Resúmenes: `RUC-RC-AAAAMMDD-n` y bajas `RUC-RA-AAAAMMDD-n`.
- **Envío (SEE Contribuyente, servicio web SOAP `billService`):** `sendBill` recibe el nombre y un ZIP con **un solo XML** y devuelve un ZIP con el XML de la constancia (CDR); `sendSummary` / `sendPack` devuelven un **ticket** que se consulta con `getStatus`. Seguridad WS-Security **UsernameToken** con credenciales de Clave SOL.
- **Firma:** dentro de `ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent`, elemento `ds:Signature` con `Id="SignSUNAT"`, canonicalización C14N 2001, transformación *enveloped-signature*, `Reference URI=""`, `KeyInfo` con `X509Certificate`.
- **CDR:** `ApplicationResponse` con `cac:DocumentResponse/cac:Response` (`cbc:ReferenceID`, `cbc:ResponseCode`, `cbc:Description`), `cac:DocumentReference/cbc:ID` y `cac:RecipientParty`. El archivo del CDR se llama `R-` + nombre del archivo enviado.

### Sin cambios entre versiones
El catálogo 07 aparece completo solo en el anexo de 2017; en los anexos de 2019–2026 que descargué no se redefine, y no encontré una modificación. No puedo demostrar que sea la versión vigente.

## Sigue SIN verificar (no se pudo obtener)
- **Manual del programador y guía XML UBL 2.1 vigentes** (`cpe.sunat.gob.pe`): el sitio devuelve 403 a descargas automáticas y no se eludió. Solo se leyó el manual de **2016**, que describe el SEE del contribuyente.
- **Algoritmos de firma vigentes.** El ejemplo de 2016 usa RSA-SHA1/SHA1; hoy deberían exigirse algoritmos más fuertes (SHA-256), pero no lo pude confirmar. El emulador usa RSA-SHA256.
- **Protocolo y endpoints propios del OSE** que se contrate (pueden diferir del SEE del contribuyente), códigos de error/observación del CDR (0 = aceptado según ejemplos; 2xxx rechazo y 4xxx observaciones **no confirmados**), esquemas XSD de SUNAT y reglas de validación completas.
- **Flujo de boletas** (¿envío individual u resumen diario?) y de notas de crédito/débito: pendiente para cuando se implementen.
- **Tipos de operación, precio, leyendas y detracción** distintos de venta interna.
- **Prefijo de la firma:** el ejemplo de SUNAT (2016) usa el prefijo `ds:`; la firma generada con .NET usa el espacio de nombres XMLDSig por defecto (equivalente en XML, pero no se pudo confirmar que el OSE lo acepte; cambiar el prefijo tras firmar invalida la firma).
- **Esquemas UBL 2.1:** se obtienen del estándar OASIS, no de SUNAT.

Por todo esto el emulador **no demuestra conformidad**; la homologación con el OSE elegido sigue siendo obligatoria (ADR 0006).

## Boletas, notas, resumen diario y baja (verificado el 2026-12-10)

Fuentes: [Anexos B, C y D de la R.S. 245-2017](https://www.sunat.gob.pe/legislacion/superin/2017/anexoB,C,D-245-2017.pdf), [catálogos, R.S. 318-2017](https://www.sunat.gob.pe/legislacion/superin/2017/anexosV-318-2017.pdf), [R.S. 000048-2026](https://www.sunat.gob.pe/legislacion/superin/2026/000048-2026.pdf) y [sus anexos](https://www.sunat.gob.pe/legislacion/superin/2026/anexo-000048-2026.pdf), [R.S. 000143-2026](https://www.sunat.gob.pe/legislacion/superin/2026/000143-2026.pdf), [guía XML del resumen de boletas](http://contenido.app.sunat.gob.pe/insc/ComprobantesDePago+Electronicos/Guias_manualesabr2013/GUIA+XML+Resumen+de+Boletas+revisado.pdf) (antigua) y el manual del programador de 2016.

### Confirmado
- **Catálogo 09** (nota de crédito): 01 anulación de la operación, 02 anulación por error en el RUC, 03 corrección por error en la descripción, 04 descuento global, 05 descuento por ítem, 06 devolución total, 07 devolución por ítem, 08 bonificación, 09 disminución en el valor, 10 otros.
- **Catálogo 10** (nota de débito): 01 intereses por mora, 02 aumento en el valor, 03 penalidades. Las notas de débito por penalidades se emiten siempre como operaciones **inafectas**.
- **Catálogo 11** (tipo de valor en el resumen): 01 gravado, 02 exonerado, 03 inafecto, 04 exportación, 05 gratuitas. **Catálogo 19** (estado del ítem): 1 adicionar, 2 modificar, 3 anulado.
- **Series:** boleta empieza con B; las notas, con F o B según el documento que modifican.
- **Baja:** desde la R.S. 000048-2026 (en vigor el 1 de enero de 2027), las boletas y sus notas **solo** se anulan con el resumen diario; la comunicación de baja queda para las facturas. Plazo: 7 días calendario desde el día siguiente a la generación.
- **Ticket:** `sendSummary` devuelve un ticket; `getStatus` responde 0 (procesado), 98 (en proceso) o 99 (con errores).
- **XML de resumen:** raíz `SummaryDocuments` (`urn:sunat:names:specification:ubl:peru:schema:xsd:SummaryDocuments-1`), extensiones `sac` (`...:SunatAggregateComponents-1`), identificador `RC-AAAAMMDD-n`; baja `VoidedDocuments`, `RA-AAAAMMDD-n`. Hasta 500 líneas por resumen.

### Sin verificar
- **Versión vigente del XML** de resumen y baja (`CustomizationID`): las guías accesibles son antiguas. Se usa UBL 2.0 y `CustomizationID` 1.1 en el resumen y 1.0 en la baja.
- **No hay XSD de SUNAT** para resumen ni baja: el emulador solo comprueba su estructura con reglas propias.
- **Identificación en boletas:** el umbral de S/ 700 viene de fuentes secundarias. Queda como parámetro (`sales.boleta.id_threshold`).
- Plazo para anular una boleta por resumen: se aplica el mismo de 7 días desde la aceptación.
