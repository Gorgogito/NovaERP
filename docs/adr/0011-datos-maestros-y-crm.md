# ADR 0011 · Datos maestros y CRM

- **Estado:** aceptada · **Fecha:** 2026-12-09

**Decisiones.**
- **Socios de negocio:** una sola entidad con roles cliente/proveedor (puede ser ambos). Código automático (`SN-00000001`) por serie sin saltos. Documento obligatorio salvo tipo `0` (sin documento, p. ej. "clientes varios"); único por (tipo, número). Contactos aparte. Campos de usuario en `jsonb` validados por `IUdfValidator` (entidades `md.partner`, `md.item`).
- **Validación de RUC:** 11 dígitos, prefijo (10, 15, 16, 17, 20) y dígito verificador módulo 11 con pesos 5-4-3-2-7-6-5-4-3-2; `(11 − suma mod 11) mod 10`. Contrastado con la implementación de `python-stdnum`, cuyos prefijos válidos son 10, 15, 17 y 20: **el prefijo 16 lo agregué yo y no pude confirmarlo**. Esto solo valida el formato; no consulta si el contribuyente existe o está activo (eso sería el padrón SUNAT). DNI: 8 dígitos, sin dígito verificador.
- **Tipos de documento** (`0,1,4,6,7,A`): del catálogo 06 de SUNAT según mi conocimiento; **verificar contra el catálogo vigente al integrar la facturación electrónica**.
- **Artículos:** el código no cambia una vez creado; unidades de medida con códigos UN/ECE (NIU, ZZ, KGM, LTR, MTR, BX) y afectación del IGV (gravado, exonerado, inafecto), pendiente de mapear a los códigos SUNAT en la rebanada de facturación. Sin listas de precios todavía (un precio de lista por artículo).
- **CRM:** oportunidades con etapas fijas sembradas (nuevo, calificado, propuesta, negociación, ganada, perdida) con probabilidad; historial de cambios; perder exige motivo; una oportunidad cerrada no se edita hasta reabrirla; el cambio de etapa bloquea la fila. Pipeline ponderado = monto × probabilidad. Las etapas aún no se pueden configurar desde la interfaz.
- **Fronteras entre módulos:** CRM valida el socio mediante `IPartnerLookup` (en `MasterData.Contracts`); no hay claves foráneas entre esquemas de módulos distintos. El nombre del socio se copia (instantánea) a la oportunidad.

**Pendiente.** Direcciones múltiples, listas de precios, grupos de socios, importación masiva, consulta al padrón SUNAT, leads/campañas, asignación de actividades a usuarios, calendario.
