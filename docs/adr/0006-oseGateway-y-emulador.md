# ADR 0006 · Facturación electrónica mediante `IOseGateway` y OSE emulado

- **Estado:** aceptada · **Fecha:** 2026-12-09

**Contexto.** La facturación se hará a través de un OSE, aún sin proveedor contratado. El proyecto `Business` tiene un simulador (`IOseSimuladoClient`) que no genera UBL 2.1 real ni firma.

**Decisión.**
- El módulo de facturación electrónica depende solo de la interfaz `IOseGateway` (envío síncrono, envío por lote con ticket y consulta de ticket).
- Dos implementaciones: **emulador** (herramienta propia en `tools/OseEmulator`, no se despliega en producción) y, más adelante, el **adaptador del OSE real**.
- El emulador valida UBL 2.1 contra los XSD oficiales y la firma XMLDSig con un certificado de prueba, y devuelve un CDR; permite inyectar fallos.
- Todo resultado emulado lleva el ambiente `SIMULACION` y nunca se confunde con uno real.

**Límite.** Un emulador no demuestra conformidad. Antes de producción hay que homologar con el OSE elegido.
