# ADR 0003 · PostgreSQL como base de datos

- **Estado:** aceptada · **Fecha:** 2026-12-09

**Contexto.** El producto es de uso libre (MIT), se ofrecerá SaaS y on-premise, y manejará contabilidad e inventario valorizado.

**Decisión.** PostgreSQL (17 o superior). Dinero siempre en `numeric` (en C#, `decimal`), nunca en `double`/`float`. Campos definidos por el usuario en `jsonb` con metadatos validados por la aplicación (se confirmará con una prueba en la Rebanada 1).

**Consecuencias.** Se abandona SQL Server (el proyecto `Business` lo usaba): su licencia comercial contradice el modelo libre. Migrar la lógica de `Business` exige reemplazar el acceso a datos.

**Descartadas.** SQL Server, MySQL/MariaDB, Oracle, HANA.
