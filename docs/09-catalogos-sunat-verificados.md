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

## Aún NO verificado en fuente primaria
- **Formato de la serie.** El texto hallado solo dice que las **notas** que modifican una factura llevan serie de 4 caracteres que empieza con F (y con B las de boleta). Que las facturas usen `F` + 3 caracteres y las boletas `B` + 3 es la convención que implementé; falta la cita de la resolución específica.
- **Correlativo:** hasta 8 posiciones iniciando en 1 (confirmado en resoluciones de SUNAT); coincide con el relleno a 8 dígitos usado.
- Reglas de validación del OSE (códigos de error, XSD, reglas de negocio), esquema de firma y estructura del CDR: pendientes de leer la guía XML UBL 2.1 de factura y el manual del programador de SUNAT.
- Catálogos 16, 17, 51, 52, 53 y 54 (precio, tipo de operación, leyendas, detracción): se verificarán al armar el XML.
