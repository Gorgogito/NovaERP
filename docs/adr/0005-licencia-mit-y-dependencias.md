# ADR 0005 · Licencia MIT y política de dependencias

- **Estado:** aceptada · **Fecha:** 2026-12-09

**Decisión.** NovaERP se publica bajo **MIT**. Solo se aceptan dependencias con licencias permisivas: MIT, Apache-2.0, BSD-2/3-Clause, ISC, PostgreSQL, 0BSD, CC0, Unlicense. Quedan **excluidas** GPL/AGPL/LGPL con enlace, y toda licencia con restricciones de uso o de ingresos.

**Verificación automática (CI):** `nuget-license` para NuGet (con la lista `infra/allowed-licenses.json`) y `license-checker-rseidelsohn` para npm; además `dotnet list package --vulnerable` y `npm audit`. Los paquetes cuya licencia no se puede leer del metadato se declaran en `infra/license-overrides.json` con enlace a la licencia; **cada excepción debe justificarse y revisarse**.

**Excepciones vigentes (solo pruebas, no se distribuyen):** `Mono.Cecil` (MIT), `NetArchTest.Rules` (MIT según su repositorio), `xunit.abstractions` (Apache-2.0). Declaradas a partir de mi conocimiento del repositorio de cada proyecto; **conviene confirmarlas abriendo los enlaces**.

**Evitados deliberadamente.** AutoMapper ≥ 15 (licencia comercial, **sin verificar**), FluentAssertions ≥ 8 (licencia comercial, **sin verificar**), QuestPDF (condiciones por ingresos, sin verificar), MediatR/MassTransit recientes (cambios de licencia, sin verificar). Antes de adoptar cualquiera, revisar su licencia vigente.
