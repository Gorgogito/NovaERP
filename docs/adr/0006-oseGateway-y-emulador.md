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
- **Módulo `NovaERP.Modules.EInvoicing`:** generador UBL 2.1 de la factura (`UblInvoiceBuilder`), firma XMLDSig envuelta con RSA-SHA256 (`XmlSigner`, paquete Microsoft `System.Security.Cryptography.Xml` 10.0.16, MIT), nombres de archivo (`FileNames`), ZIP con límite de tamaño (`Packaging`), lectura del CDR (`CdrReader`) y monto en letras.
- **Emulador `tools/OseEmulator`:** valida ZIP, nombre, **esquema UBL 2.1 de OASIS** (XSD incrustados, ver `Schemas/NOTICE.md`), **firma digital** y reglas de negocio de los anexos de SUNAT (serie F, correlativo de hasta 8 dígitos, RUC del emisor y del adquirente, cuadre de importes, fecha, duplicados). Devuelve un CDR con ambiente `SIMULACION`. Permite inyectar fallos (`Fault.Unavailable`, `Fault.Reject`).
- **Códigos de rechazo `EMU-nnn` propios:** no son los códigos reales de SUNAT/OSE (que no se pudieron verificar, `docs/09`). El plazo de 7 días de envío es una regla propia del emulador.
- **Alcance actual:** solo factura (01), venta interna (0101), moneda PEN/USD/EUR. Boletas, notas de crédito/débito, resumen diario, comunicación de baja y envío por lote con ticket **no están implementados**.
- **Sin verificar:** estructura exacta de la guía XML UBL 2.1 vigente (p. ej. `CustomizationID`, forma de pago a crédito con cuotas, leyendas), algoritmos de firma exigidos hoy y protocolo del OSE real (`cpe.sunat.gob.pe` bloquea las descargas automáticas). La conformidad solo se demuestra homologando con el OSE elegido.
