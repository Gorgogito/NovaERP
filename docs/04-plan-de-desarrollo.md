# 04 · Plan de desarrollo de NovaERP

> **Actualización de la segunda ronda (ver doc 05 §7-§11):** el equipo real es **1 persona + asistente de IA**, la licencia es **MIT**, y la facturación electrónica irá por **OSE emulado** durante el desarrollo. **El cronograma y el equipo de este documento quedan reemplazados por el plan recalibrado del doc 05 §10.** **Alcance ampliado:** aprobaciones, producción/MRP, CRM, servicio, activos fijos y RR. HH. **entran al MVP** (doc 05 §12-§16). Se conservan de este documento la arquitectura, dependencias, estrategia de pruebas, despliegue y riesgos.

> **Actualización 2026-12-08 (ver doc 05):** Perú es el país objetivo, así que la **localización SUNAT entra en el MVP** (la Fase 10 se adelanta y se parte en 6b/6c). Distribución **SaaS y on-premise**. Sin compatibilidad con SAP. Las estimaciones suponen aún un equipo de 5-6 personas (**dato por confirmar**).

Todo es **[I]**. Las estimaciones son órdenes de magnitud para un equipo de referencia de **5-6 personas** (2 backend, 2 frontend/full-stack, 1 QA, 1 analista funcional contable a tiempo parcial, más un líder técnico). Se ajustan una vez confirmado el equipo (doc 03 §8). Sin localización fiscal de ningún país.

## 1. Arquitectura propuesta
Monolito modular .NET + PostgreSQL + React (doc 03). Estructura de la solución:

```
NovaERP/
  src/
    Host/                      # API, composición, middleware
    BuildingBlocks/            # Dinero/Moneda, Result, eventos, outbox, auditoría
    Modules/
      Platform/                # Sociedades (tenants), usuarios, roles, series, parámetros
      Metadata/                # Campos/objetos definidos por el usuario
      Finance/                 # Plan de cuentas, asientos, periodos, dimensiones, conciliación
      BusinessPartners/        # Clientes, proveedores, leads
      Inventory/               # Artículos, almacenes, lotes/series, valorización
      Sales/                   # Cotización->Pedido->Entrega->Factura, cobros
      Purchasing/              # Solicitud->Pedido->Recepción->Factura, pagos
      Banking/                 # Cuentas, depósitos, conciliación
      Approvals/               # Plantillas y bandeja de aprobación
      Reporting/               # Informes, consultas, dashboards
      Production/              # BOM, órdenes, MRP
      Crm/ Projects/ Service/ FixedAssets/
    Web/                       # React + TypeScript
  tests/ docs/ infra/
```
Reglas: un módulo sólo accede a otro por su **contrato público** (interfaces/eventos); un esquema PostgreSQL por módulo; ninguna FK entre esquemas de distintos módulos (referencia por ID); pruebas de arquitectura (NetArchTest) que fallen si se rompe la regla.

**Componentes transversales desde la Fase 0:** multi-tenant (sociedad), motor de numeración, `Money` con moneda, auditoría por eventos, permisos, metadatos extensibles, importación/exportación, internacionalización.

## 2. Dependencias entre funcionalidades
```
Platform ──> Metadata
Platform ──> Finance ──> BusinessPartners ──> Sales ─────┐
                  │            │                         ├──> Banking (cobros/pagos)
                  └──> Inventory ──> Purchasing ─────────┘
Sales/Purchasing/Inventory ──> Approvals ──> Reporting
Inventory + Purchasing ──> Production(BOM/MRP)
BusinessPartners ──> CRM/Oportunidades ; Sales ──> Servicio/Proyectos
```
Camino crítico: **Platform → Finance (motor de contabilización) → Inventory (valorización) → Sales/Purchasing**.

## 3. Fases, hitos y entregables

| Fase | Contenido | Duración est. | Entregable / hito |
|---|---|---|---|
| **0. Descubrimiento y cimientos** | Fijar versión de referencia de SAP B1; validar reglas [P] con guía de usuario o instancia demo/trial; glosario; decisiones (doc 03 §8); repositorio, CI/CD, esqueleto de solución; ADRs | 4-6 semanas | Backlog priorizado, ADRs, pipeline funcional, "hola mundo" desplegado |
| **1. Plataforma** | Tenants/sociedades, usuarios, roles/permisos, series, monedas y tipos de cambio, parámetros, auditoría, metadatos (UDF), importación base, UI shell (login, menú, rejillas, formularios) | 8-10 semanas | Hito H1: login multiusuario, maestros de configuración, UDF en una entidad |
| **2. Finanzas núcleo** | Plan de cuentas, asientos manuales, motor de contabilización, periodos, dimensiones, conciliación básica, balance de comprobación/mayor | 8-10 semanas | H2: contabilidad cuadrada con informes básicos y periodos |
| **3. Maestros comerciales** | Socios de negocio, artículos, almacenes, listas de precios, impuestos | 6-8 semanas | H3: maestros completos con importación |
| **4. Inventario** | Movimientos, valorización (media móvil primero, luego FIFO), lotes/series, recuento, transferencias | 8-10 semanas | H4: stock valorizado contabilizado |
| **5. Ventas y Compras** | Cadena documental con trazabilidad y cantidad abierta, borradores, anticipos, devoluciones y notas de crédito, impresión PDF | 14-18 semanas | H5: ciclo completo Order-to-Cash y Procure-to-Pay sin pagos |
| **6. Cobros, pagos y banca** | Aplicación a facturas, pagos a cuenta, depósitos, conciliación bancaria, antigüedad de saldos | 8-10 semanas | **H6 / MVP:** ciclo contable-comercial completo |
| **6b. Localización Perú (MVP)** | PCGE, IGV/ISC/ICBPER, detracciones/retenciones/percepciones, tipo de cambio SUNAT, boleta/factura/notas/guía de remisión en UBL 2.1 con firma digital, CDR, resumen diario, adaptador OSE/PSE y/o SUNAT directo, PLE (Ventas, Compras, Diario, Mayor) | 12-16 semanas | **H6b / MVP Perú:** facturar legalmente y llevar libros electrónicos |
| **6c. Empaquetado dual** | Imágenes Docker, instalador on-premise, actualizaciones, respaldos, aprovisionamiento de tenants SaaS, licencia y telemetría opt-in | 4-6 semanas | H6c: instalación on-premise y entorno SaaS operativos |
| **7. Aprobaciones y reportes** | Plantillas de autorización, alertas, informes financieros y operativos, dashboard, consultas guardadas | 8-10 semanas | H7: control y analítica |
| **8. Producción y MRP** | BOM, órdenes de fabricación, backflush, MRP, recomendaciones | 12-14 semanas | H8 |
| **9. Ampliaciones** | CRM/oportunidades, proyectos, servicio, activos fijos, RR. HH. básico | 12-20 semanas | H9 |
| **10. Integraciones** | API pública/webhooks, conectores, importadores genéricos (CSV/Excel) | 6-10 semanas | H10 |

**Estimación total [I]:** MVP Perú (hasta Fase 6c): **~17-22 meses calendario** con el equipo de referencia (~90-115 personas-mes). Producto con aprobaciones, producción/MRP y ampliaciones: **~26-32 meses**. Márgenes amplios: la incertidumbre es alta hasta cerrar la Fase 0.

## 4. Estrategia de pruebas
- **Unitarias de dominio** (reglas contables, valorización, redondeos) con alta cobertura; pruebas basadas en propiedades para invariantes (el asiento siempre cuadra; stock = suma de movimientos).
- **Integración** con PostgreSQL real (Testcontainers) por módulo y entre módulos vía contratos.
- **Escenarios de negocio (BDD)** de punta a punta: *Cotización → Factura → Cobro → Estado de cuenta*; *Compra → Recepción → Factura → Pago*; *Cierre de periodo*.
- **Pruebas de conformidad contra SAP B1 [P]:** si se obtiene instancia demo/trial, ejecutar los mismos escenarios y comparar asientos, costos y saldos.
- **Contrato de API** (OpenAPI + pruebas de contrato) y **E2E** (Playwright) para flujos críticos.
- **Rendimiento:** datos sintéticos (1-10 M de líneas) y objetivos de latencia por pantalla.
- **Seguridad:** SAST/dependencias en CI, pruebas de autorización por rol, OWASP ASVS como lista de control.
- **Migración:** pruebas de importación con datos reales anonimizados.

## 5. Despliegue
- Contenedores Docker; entornos dev / test / staging / prod; IaC (Terraform o Bicep).
- Base de datos: migraciones versionadas automatizadas, compatibles hacia atrás (expand/contract); respaldo diario y PITR.
- **Multi-tenant:** empezar con un esquema/BD por cliente o una BD con `tenant_id` y RLS (decidir en Fase 0 según modelo SaaS u on-premise).
- Releases con *feature flags*; despliegues sin tiempo de inactividad cuando se pueda; observabilidad y alertas desde la Fase 1.
- Versionado semántico y política de LTS para clientes on-premise.

## 6. Riesgos
| # | Riesgo | Prob. | Impacto | Mitigación |
|---|---|---|---|---|
| R1 | **Alcance inabarcable** al "replicar" SAP B1 completo | Alta | Alto | Entregar por flujos verticales; MVP acotado; backlog formal de "no ahora" |
| R2 | Reglas de negocio mal comprendidas (contabilización, costeo) por no tener la fuente | Alta | Alto | Fase 0 con experto contable; instancia demo SAP; pruebas de conformidad |
| R3 | **Localización Perú** (UBL 2.1, firma, CDR, PLE, cambios de SUNAT) | Alta | Alto | Módulo aislado con adaptadores; ambiente de pruebas SUNAT/OSE desde la Fase 2; asesor tributario; versionar catálogos |
| R13 | Mantener SaaS y on-premise a la vez | Media | Medio | Un solo artefacto contenedorizado; configuración por entorno; migraciones automáticas; pruebas de instalación en CI |
| R14 | Licencia libre limita componentes (grillas, reportes, PDF) | Media | Medio | Elegir librerías libres en Fase 0; spike de reportes y PDF; abstraer detrás de interfaces |
| R4 | Errores de redondeo/moneda | Media | Alto | `decimal` en todo, política de redondeo única, pruebas de propiedades |
| R5 | Rendimiento de reportes y valorización | Media | Medio | Vistas materializadas, particionamiento, índices, CQRS ligero |
| R6 | Extensibilidad UDF mal diseñada (difícil de migrar) | Media | Alto | Spike en Fase 1; decidir `jsonb` vs columnas dinámicas con prueba de carga |
| R7 | Acoplamiento entre módulos | Media | Medio | Pruebas de arquitectura, contratos, revisiones |
| R8 | Migración desde SAP/otros sistemas | Media | Medio | Importadores desde Fase 3; mapeo documentado |
| R9 | Propiedad intelectual: copiar UI, nombres o documentación de SAP | Baja | Alto | Replicar **funcionalidad** no código, marcas ni textos; revisión legal **[P]** |
| R10 | Dependencia de personas clave y rotación | Media | Medio | Documentación (ADRs), revisiones de código, rotación de módulos |
| R11 | Seguridad y cumplimiento (datos financieros, auditoría) | Media | Alto | Registro de auditoría inmutable, RBAC, SoD, cifrado, pruebas de seguridad |
| R12 | Subestimación | Alta | Medio | Estimar por hito, medir velocidad real tras Fase 1 y recalibrar |

## 7. Próximos pasos propuestos
1. Revisar los 4 documentos y resolver las preguntas de doc 03 §8.
2. Decidir la versión de referencia de SAP B1 y cómo acceder a una instancia demo o a la guía de usuario oficial para verificar los puntos **[P]** y **[K]**.
3. Cerrar el alcance del MVP (propuesta: hasta Fase 6c, Perú).
4. Iniciar la Fase 0: crear repositorio, estructura de solución, CI y ADRs.
