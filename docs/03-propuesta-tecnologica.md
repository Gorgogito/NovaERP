# 03 · Propuesta tecnológica para NovaERP

> **Actualización 2026-12-08 (ver doc 05):** el equipo trabaja en **C#**, el país es **Perú**, se distribuirá **SaaS y on-premise**, será **independiente de SAP** y de **uso libre** (sin referencias de costo). La recomendación C#/.NET + PostgreSQL + React queda **confirmada**. Se debe usar solo componentes de licencia libre. Las comparaciones de costo y licencias comerciales de abajo ya no aplican.

Todo el contenido es **[I]** (evaluación propia). Las puntuaciones son juicio razonado, no mediciones. Supuestos a confirmar con el equipo: tamaño y experiencia del equipo, país objetivo (localización fiscal), nube vs. on-premise, presupuesto.

## 1. Requisitos que condicionan la elección
1. Integridad transaccional fuerte (contabilidad de partida doble, inventario valorizado).
2. Dominio rico en reglas → lenguaje tipado, buen soporte de modelado.
3. Extensibilidad en tiempo de ejecución (campos/objetos de usuario) sin recompilar.
4. Multi-sociedad/multi-tenant, multimoneda.
5. API-first, UI web con muchas rejillas, formularios y reportes.
6. Mantenibilidad a 10+ años y costo de licencias bajo.

## 2. Alternativas de backend
| Criterio (1-5) | **C# / ASP.NET Core** | Java / Spring Boot | TypeScript / NestJS | Python / Django (o FastAPI) | Go |
|---|---|---|---|---|---|
| Tipado y modelado de dominio | 5 | 5 | 4 | 3 | 4 |
| Rendimiento | 5 | 5 | 3 | 2-3 | 5 |
| Productividad en CRUD/ERP | 4 | 3 | 4 | 5 (Django admin) | 2 |
| Ecosistema ERP (reportes, PDF, Excel, colas) | 5 | 5 | 4 | 4 | 3 |
| Contratar / mantener | 4 | 5 | 5 | 5 | 3 |
| Un solo lenguaje front+back | No | No | **Sí** | No | No |

Notas: Django da velocidad inicial pero la lógica contable pesada y el tipado fuerte favorecen C#/Java. NestJS ahorra un lenguaje pero JS carece de decimal nativo (riesgo en dinero; exige librería). Go es excelente en infraestructura, no en dominio con muchas reglas.

**Odoo/ERPNext como base:** descartado como base. El objetivo es un producto propio y esos marcos imponen su modelo, su licencia (LGPL/AGPL/GPL según el caso, **[P] verificar**) y su arquitectura. Sí sirven como **referencia funcional**.

## 3. Base de datos
| Opción | Pros | Contras |
|---|---|---|
| **PostgreSQL** | Gratis, `numeric` exacto, `jsonb` para campos de usuario, transacciones DDL, RLS (aislamiento multi-tenant), particionamiento, extensiones, excelente soporte en la nube | Menos herramientas BI nativas que SQL Server |
| SQL Server | Muy buen tooling, afín a .NET | Licencia costosa (salvo Express, limitado) |
| MySQL/MariaDB | Gratis, extendido | Menos robusto en SQL avanzado y concurrencia de reporting |
| Oracle / HANA | Potentes | Costo y dependencia |

**Recomendación: PostgreSQL** (16+). Para campos de usuario: columnas `jsonb` por entidad + tabla de metadatos validados en aplicación, con índices GIN/expresión para los campos filtrables.

## 4. Frontend
| Opción | Evaluación |
|---|---|
| **React + TypeScript** (Vite) con TanStack Table/Query, un kit de componentes | Mayor ecosistema, contratación fácil; rejillas de datos potentes (AG Grid Community / TanStack) |
| Angular | Muy bueno para ERP (estructura estricta), curva más alta |
| Blazor | Un solo lenguaje con C#, ecosistema de rejillas menor, riesgo con latencia/WebSocket |
| Vue | Válido, ecosistema empresarial menor |

**Recomendación: React + TypeScript.** Alternativa razonable si el equipo domina Angular.

## 5. Arquitectura
| Opción | Veredicto |
|---|---|
| Microservicios desde el día 1 | **No.** Los módulos de un ERP comparten transacciones (documento + asiento + stock); distribuirlas al inicio añade complejidad sin beneficio |
| Monolito en capas tradicional | Se degrada hacia espagueti con el tiempo |
| **Monolito modular** (módulos con fronteras estrictas, un solo despliegue, una BD con esquema por módulo) | **Recomendado.** Transacciones ACID simples, fronteras listas para extraer servicios después |

Patrones: DDD táctico en los módulos con reglas complejas (finanzas, inventario); CQRS ligero para reportes (vistas/materialized views); **outbox** para eventos/integraciones; eventos de dominio entre módulos dentro del proceso.

## 6. Combinación recomendada

| Capa | Tecnología |
|---|---|
| Backend | **C# 13 / .NET 9 LTS o superior, ASP.NET Core**, monolito modular |
| Acceso a datos | EF Core (escritura/dominio) + Dapper o SQL puro (reportes/consultas pesadas); migraciones con EF Migrations o Flyway |
| BD | **PostgreSQL** |
| Caché/colas | Redis (opcional al inicio); Hangfire o Quartz (jobs); outbox + broker (RabbitMQ) cuando haga falta |
| Autenticación | OpenIddict o Keycloak (OIDC); RBAC + permisos por acción/dato; MFA |
| API | REST + OpenAPI; versionado; webhooks |
| Frontend | React + TypeScript, Vite, TanStack Query/Table, formularios con React Hook Form + Zod |
| Reportes/PDF | QuestPDF o similar para documentos; motor de informes a elegir **[P]**; exportación Excel (ClosedXML) |
| Búsqueda | PostgreSQL FTS al inicio; OpenSearch solo si se justifica |
| Observabilidad | OpenTelemetry, Serilog, Grafana/Prometheus |
| Pruebas | xUnit, Testcontainers (PostgreSQL real), Playwright (E2E) |
| CI/CD / despliegue | GitHub Actions o Azure DevOps; Docker; Kubernetes o Docker Compose en VPS según tamaño |

**Justificación resumida**
- C#: tipado fuerte, `decimal`, rendimiento, herramientas maduras y licencia libre; muy buen soporte para un dominio de reglas contables.
- PostgreSQL: costo cero, exactitud numérica, `jsonb` para extensibilidad, RLS para multi-tenant.
- Monolito modular: la unidad de consistencia de un ERP es la transacción de documento.
- React/TS: mayor oferta de talento y componentes de rejillas.
- Todo abierto: sin costos de licencia obligatorios.

**Licencias:** el producto es de uso libre, así que **se descartan componentes comerciales** (AG Grid Enterprise, Syncfusion, DevExpress, etc.). Se usan TanStack Table/MUI X Community, ClosedXML (MIT), OpenIddict (Apache-2.0) y un generador de PDF de licencia compatible **[P: verificar licencia de QuestPDF para uso libre]**. La licencia de NovaERP es **MIT** (decidido): solo dependencias permisivas; **QuestPDF se descarta** por sus condiciones de licencia **[P]**.

## 7. Alternativa de respaldo
Si el equipo es mayormente JavaScript: **NestJS + PostgreSQL + React**, con `decimal.js`/montos en enteros y reglas estrictas de lint. Si es Java: **Spring Boot + PostgreSQL + React**. La arquitectura (monolito modular, PostgreSQL, API-first) se mantiene.

## 8. Decisiones
Resueltas: C#; Perú; SaaS + on-premise (mismo artefacto en contenedores, multi-tenant configurable: una BD por tenant en SaaS pequeño/on-premise, `tenant_id` + RLS cuando se necesite densidad); sin compatibilidad SAP.
Pendientes: licencia del producto, tamaño de equipo y plazo, OSE/PSE vs SUNAT directo (doc 05 §6).
