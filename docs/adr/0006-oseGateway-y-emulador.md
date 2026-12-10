# ADR 0006 · Facturación electrónica mediante `IOseGateway` y OSE emulado

- **Estado:** aceptada · **Fecha:** 2026-12-09

**Contexto.** La facturación se hará a través de un OSE, aún sin proveedor contratado. El proyecto `Business` tiene un simulador (`IOseSimuladoClient`) que no genera UBL 2.1 real ni firma.

**Decisión.**
- El módulo de facturación electrónica depende solo de la interfaz `IOseGateway` (envío síncrono, envío por lote con ticket y consulta de ticket).
- Dos implementaciones: **emulador** (herramienta propia en `tools/OseEmulator`, no se despliega en producción) y, más adelante, el **adaptador del OSE real**.
- El emulador valida UBL 2.1 contra los XSD oficiales y la firma XMLDSig con un certificado de prueba, y devuelve un CDR; permite inyectar fallos.
- Todo resultado emulado lleva el ambiente `SIMULACION` y nunca se confunde con uno real.

**Límite.** Un emulador no demuestra conformidad. Antes de producción hay que homologar con el OSE elegido.

## Implementación (rebanada 6a)
- **Contratos:** `NovaERP.Modules.EInvoicing.Contracts` (`IOseGateway.SendBillAsync(nombreZip, zip)` → `OseResponse`; `EInvoiceData`, `ReceiptInfo`).
- **Módulo `NovaERP.Modules.EInvoicing`:** generador UBL 2.1 de la factura (`UblInvoiceBuilder`), firma XMLDSig envuelta con RSA-SHA256 (`XmlSigner`, con `System.Security.Cryptography.Xml` del framework compartido de ASP.NET Core, sin paquete NuGet adicional), nombres de archivo (`FileNames`), ZIP con límite de tamaño (`Packaging`), lectura del CDR (`CdrReader`) y monto en letras.
- **Emulador `tools/OseEmulator`:** valida ZIP, nombre, **esquema UBL 2.1 de OASIS** (XSD incrustados, ver `Schemas/NOTICE.md`), **firma digital** y reglas de negocio de los anexos de SUNAT (serie F, correlativo de hasta 8 dígitos, RUC del emisor y del adquirente, cuadre de importes, fecha, duplicados). Devuelve un CDR con ambiente `SIMULACION`. Permite inyectar fallos (`Fault.Unavailable`, `Fault.Reject`).
- **Códigos de rechazo `EMU-nnn` propios:** no son los códigos reales de SUNAT/OSE (que no se pudieron verificar, `docs/09`). El plazo de 7 días de envío es una regla propia del emulador.
- **Alcance actual:** solo factura (01), venta interna (0101), moneda PEN/USD/EUR. Boletas, notas de crédito/débito, resumen diario, comunicación de baja y envío por lote con ticket **no están implementados**.
- **Sin verificar:** estructura exacta de la guía XML UBL 2.1 vigente (p. ej. `CustomizationID`, forma de pago a crédito con cuotas, leyendas), algoritmos de firma exigidos hoy y protocolo del OSE real (`cpe.sunat.gob.pe` bloquea las descargas automáticas). La conformidad solo se demuestra homologando con el OSE elegido.

## Integración con ventas (rebanada 6b)
- **Generar al emitir, enviar después.** `IElectronicInvoicing.PrepareAsync` guarda el XML UBL (sin firmar) en la **misma transacción** que la factura (si no se puede generar, no se emite). El **firmado y el envío** ocurren tras confirmar: una falla del OSE no deshace la factura; el comprobante queda `pending` o `send_error` y se reintenta (`POST /api/einvoicing/documents/{id}/send` o `send-pending`).
- **Estados:** `pending` (sin enviar), `send_error` (no hubo respuesta; reintentable), `accepted` y `rejected` (finales; un rechazo no se reenvía y debe corregirse con nota de crédito y comprobante nuevo, aún no implementado).
- **Firma una sola vez:** el XML firmado se guarda antes de enviar; los reintentos envían exactamente el mismo. Triggers de base de datos impiden modificar el XML, borrar comprobantes o cambiar un estado final.
- **Envíos concurrentes:** una reserva atómica (`sending_since`, caduca a los 2 min) evita que dos envíos choquen; el segundo no ve un falso «duplicado».
- **Configuración:** `Ose:Mode=emulator` registra el emulador (sin esa clave no hay OSE y los comprobantes quedan pendientes); `Ose:EmulatorMaxAgeDays` (7 por defecto). Certificado: `EInvoicing:CertificatePath` y `EInvoicing:CertificatePassword` (PFX); solo con el emulador se genera uno autofirmado de prueba en memoria. Un OSE real aún **no tiene adaptador**.
- **Datos del emisor** (RUC, razón social, domicilio) en `einvoicing.issuer`; sin ellos no se factura; el RUC no se puede cambiar una vez generados comprobantes.
- **Reglas de ventas nuevas:** una factura exige cliente con RUC válido (tipo 6); a clientes con DNI corresponde una boleta (no implementada).
- **Sin resolver:** si el OSE recibió el comprobante pero la respuesta se perdió, el reintento podría recibir un «duplicado» (el comportamiento del OSE real ante esto no está verificado); no hay reintento automático en segundo plano (solo manual o por lote); el prefijo de la firma es el de .NET (ver `docs/09`).
