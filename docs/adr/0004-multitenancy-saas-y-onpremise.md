# ADR 0004 · Multi-tenant para SaaS y on-premise

- **Estado:** **aceptada** (confirmada por el responsable del proyecto el 2026-12-09) · **Fecha:** 2026-12-09

**Contexto.** Se distribuirá como SaaS y como instalación propia del cliente. Cada cliente (empresa o grupo de empresas) es un *tenant*. `Business` usaba `EmpresaId` con un filtro global en una sola base: no aísla datos.

**Decisión.**
- Un **tenant** = una **base de datos PostgreSQL** (aislamiento fuerte, respaldo y restauración por cliente, mismo artefacto on-premise con un solo tenant).
- Un directorio central de tenants (conexión por tenant) en el SaaS.
- Dentro de un tenant, varias **empresas** (RUC) con `EmpresaId` y filtro global.
- Descartada por ahora: una base compartida con `tenant_id` y *row-level security*.

**Consecuencias.** Hace falta aprovisionamiento automático (crear base, aplicar migraciones, sembrar datos iniciales) y un procedimiento para migrar todas las bases en cada versión. El costo operativo crece con el número de clientes; se vigilará con métricas.
