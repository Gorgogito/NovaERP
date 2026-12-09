# 02 · Análisis técnico de SAP Business One (referencia para NovaERP)

**Etiquetas:** **[C]** confirmado en fuente consultada · **[K]** conocimiento general sin re-verificar · **[I]** inferido/propuesto · **[P]** pendiente. Detalle en doc 01 §0.

## 1. Arquitectura general

### 1.1 Modelo de dos capas (cliente grueso)
Documentación de SAP (v9.0) describe una arquitectura de dos capas: base de datos central (Microsoft SQL Server o SAP HANA) y la **lógica de negocio procesada mayormente en el cliente (fat client)** **[C]**. Es decir, el cliente de escritorio (Windows) contiene gran parte de las reglas; la BD no es el único guardián de la integridad.

```
 +--------------------+   +----------------------+   +------------------+
 | Cliente Windows    |   | Web Client (10.x)    |   | Integraciones    |
 | (UI API, Add-ons)  |   | (SAPUI5/Fiori) [K]   |   | externas         |
 +---------+----------+   +----------+-----------+   +--------+---------+
           |  DI Core embebido       |                        |
           |                         v                        v
           |                +----------------+       +-----------------+
           |                | Service Layer  |       | DI Server/B1iF  |
           |                | (Apache+DI Core)|      | (SOAP/XML)      |
           |                +-------+--------+       +--------+--------+
           v                        v                         v
        +---------------------------------------------------------+
        |      SQL Server / SAP HANA  (BD de sociedad + SBO-COMMON)|
        +---------------------------------------------------------+
```

### 1.2 Componentes confirmados
| Componente | Detalle | Etiqueta |
|---|---|---|
| Base de datos | MS SQL Server o SAP HANA; los instaladores del Service Layer son específicos por BD | **[C]** |
| Service Layer | API REST/OData sobre un servidor Apache; usa el mismo DI Core que el cliente; componentes: OData Parser, DI Core, Session Manager, OBServer; corre en SUSE Linux y Windows (desde 10.0 PL01) | **[C]** |
| DI API | Biblioteca .NET/COM para acceso a objetos de negocio, usada por add-ons de escritorio | **[C]** |
| DI Server | Expone DI por HTTP/SOAP con XML; descrito como en soporte pasivo | **[C, fuente secundaria]** |
| B1 Integration Framework (B1iF) | Middleware de integración basado en SAP NetWeaver/Java con escenarios (flows) | **[C]** (existencia) |
| UI API | API para extender la UI del cliente desde add-ons | **[K]** |
| Web Client | Cliente web basado en SAPUI5 (10.0) | **[K]** |
| Job Service, License Manager, Backup Service, Extension Manager | Servicios auxiliares | **[K]** |

**Observación clave:** el Service Layer y el DI API comparten la lógica de negocio y casi todos los metadatos **[C]**. Para NovaERP esto confirma que el mayor valor reside en la **capa de objetos de negocio** (validaciones + contabilización), no en la UI.

## 2. Modelo de datos

### 2.1 Convenciones **[K]**
- Una **BD por sociedad**, más una BD común `SBO-COMMON` (usuarios, sociedades, licencias).
- Tablas con prefijo **O** (cabecera/objeto) y sufijo numérico **1,2,…** para líneas y detalle: `OINV` (cabecera factura A/R), `INV1` (líneas), `INV2` (gastos adicionales), `OCRD` (socios), `OITM` (artículos), `OJDT`/`JDT1` (asiento), `OACT` (cuentas), `ORDR`/`RDR1` (pedido venta), `ODLN`/`DLN1` (entrega), `OPOR`/`POR1`, `OPCH`/`PCH1`, `ORCT`/`RCT2` (cobros), `OITW` (stock por almacén), `OWHS`, `OITL`/`ITL1` (log de movimientos de lote/serie), `OINM` (diario de movimientos de inventario), `OWOR`/`WOR1` (orden fabricación), `OITT`/`ITT1` (BOM).
- Campos de usuario con prefijo `U_`; tablas de usuario con prefijo `@`.
- Nombres, longitudes y tipos exactos: **[P]** (se obtienen del *Service Layer API Reference* y del *DI API Reference* oficiales, que describen el mapeo recurso ↔ tabla **[C]**).

### 2.2 Principios de diseño aplicables **[K]**
1. **Cabecera-líneas** para todos los documentos de marketing; mismos campos base en todos (`DocEntry`, `DocNum`, `DocType`, `CardCode`, `DocDate`, `DocDueDate`, `DocCur`, `DocTotal`, `Series`, `DocStatus`, `Canceled`, …).
2. **Trazabilidad entre documentos** con `BaseType/BaseEntry/BaseLine` en cada línea y `TargetType/TrgetEntry` en la base.
3. **Doble clave:** `DocEntry` interno secuencial; `DocNum` visible por serie.
4. **Asiento contable por transacción:** `TransId` enlaza el documento con `OJDT`/`JDT1`.
5. **Triple moneda** en líneas y asientos (moneda de transacción, local, sistema).
6. **Inventario:** saldo en `OITW` (por artículo y almacén) + libro de movimientos `OINM` (valorización) + trazas `OITL`.
7. **Borradores:** tabla separada (`ODRF`/`DRF1`) con la misma estructura.
8. **Auditoría:** tablas de log (`ADOC`, `ACRD`, `AITM`, prefijo **A**) que guardan versiones históricas de documentos y maestros **[K]**.

### 2.3 Entidades principales y relaciones (resumen)
```
Sociedad 1──* Usuario ; Sociedad 1──* Serie ; Sociedad 1──* Periodo
SocioNegocio 1──* Dirección ; 1──* Contacto ; 1──* Documento
Artículo 1──* ArtículoAlmacén *──1 Almacén
Documento 1──* Línea ; Línea *──1 Artículo ; Línea ──> Línea (base)
Documento 1──1 Asiento 1──* LíneaAsiento *──1 Cuenta
Pago 1──* AplicaciónPago *──1 Documento
Artículo 1──* Lote/Serie ; Lote ──> MovimientoInventario
OrdenFab 1──* Componente ; BOM 1──* Componente
```

## 3. Tecnologías (lo que se puede afirmar)
| Aspecto | Hallazgo | Etiqueta |
|---|---|---|
| Cliente desktop | Windows, .NET/C++ nativo; arquitectura de cliente grueso | **[C]** (arq.) / **[K]** (tecnología) |
| Servidor API | Apache HTTP Server + DI Core | **[C]** |
| Protocolo API | HTTP/REST, OData (v3 y v4 según versión) | **[C]** (OData) / **[P]** (versiones) |
| BD | SQL Server / HANA | **[C]** |
| SO servidor | Windows y SUSE Linux (Service Layer) | **[C]** |
| Web Client | SAPUI5/Fiori | **[K]** |
| Reportes | Crystal Reports; PLD | **[K]** |
| Lenguajes SDK | .NET (C#/VB.NET) para DI API/UI API; JS/cualquiera para Service Layer | **[C]** (JS/.NET) |

## 4. Transacciones, seguridad y auditoría
- **Transacciones [K]:** cada objeto de negocio (documento + asiento + inventario + saldos) se confirma en una **única transacción de BD**; si la validación falla, se revierte. En el DI API, `StartTransaction/EndTransaction` agrupa varias operaciones **[K]**; en el Service Layer, un batch con `$batch` y *changeset* **[P: verificar atomicidad]**.
- **Validación personalizada [K]:** `SBO_SP_TransactionNotification` (SQL/HANA) para bloquear una operación desde BD.
- **Concurrencia [K]:** bloqueo de registros mediante tabla de bloqueos/`UpdateDate` e incrementos de `LogInstanc`; **[P]** detalle.
- **Seguridad:**
  - Usuario/contraseña propios, integración AD/LDAP **[K]**; autorizaciones por objeto **[K]**.
  - Service Layer: sesión por `POST /b1s/v1/Login` con cookie `B1SESSION` **[K]**; límites de sesión **[P]**.
  - Cifrado en tránsito vía HTTPS **[K]**.
- **Auditoría [K]:** historial de cambios en documentos/maestros (tablas A*), registro de acceso y *Audit trail* de campos por usuario/fecha; **[P]** cobertura exacta.

## 5. APIs y servicios de integración
| API | Uso | Etiqueta |
|---|---|---|
| **Service Layer** | REST/OData; recurso por entidad (`/Orders`, `/Invoices`, `/BusinessPartners`, `/Items`); metadatos `$metadata`; `$filter`, `$select`, `$orderby`, `$top`, `$skip`, `$expand` | **[C]** (existencia y objetivo), **[K]** (detalle) |
| Service Layer – UDO | `POST /b1s/v1/<CodigoUDO>`; el nombre distingue mayúsculas; los UDO se crean vía `UserObjectsMD` | **[C]** |
| Service Layer – metadatos de usuario | UDF/UDT/UDO soportados desde v1.2 | **[C]** |
| DI API | Alto nivel de acceso a objetos, para add-ons locales | **[C]** |
| DI Server (SOAP) | XML sobre SOAP; soporte pasivo | **[C]** |
| B1iF | Orquestación de escenarios | **[C]** |
| Consultas por SQL | Queries, Views y *Stored Procedures* (lectura) | **[K]** |
| Service Layer – extensiones | *Extended scripts* para agregar lógica propia **[P]** | **[P]** |

**Idea para NovaERP [I]:** exponer una API REST (OpenAPI) con recursos equivalentes y *webhooks* de eventos; no replicar OData completo salvo que se necesite compatibilidad.

## 6. Infraestructura, rendimiento y escalabilidad
- **Despliegue [K]:** servidor de BD + servidor de licencias/servicios + clientes; en HANA, SAP recomienda HANA como motor analítico. **Requisitos concretos de hardware: [P]** (Guía de requisitos oficial del Producto, depende de versión).
- **Escalabilidad [K]:** diseñado para pyme (decenas a pocos cientos de usuarios); la escalabilidad horizontal es limitada (cliente grueso + una BD). **[I]:** NovaERP debe apuntar a escalar mejor al ser web.
- **Rendimiento [K]:** la versión HANA acelera reportes; la de SQL Server recomienda mantenimiento de índices.

## 7. Extensibilidad
- **Campos/Tablas/Objetos definidos por el usuario** **[C]**.
- **Formatted Searches, Queries, Alertas, PLD/Crystal** **[K]**.
- **Add-ons** (UI API + DI API) **[K]** y **extensiones web** (Extension Manager) **[K]**.
- **Integración** (Service Layer, B1iF) **[C]**.

## 8. Lecciones de diseño para NovaERP **[I]**
1. Centralizar **toda** la lógica de negocio en el servidor (SAP la reparte en el cliente; eso complica integraciones y seguridad).
2. Un único **motor de contabilización** invocado por todos los módulos, con transacción atómica por documento.
3. **Metadatos extensibles** (UDF/UDO) desde el diseño: tabla de metadatos + almacenamiento `jsonb` o columnas dinámicas. Decidir temprano.
4. **Modelo documento→documento** con trazabilidad y cantidad abierta calculada.
5. **Auditoría por defecto** (event log inmutable) en vez de tablas A* añadidas después.
6. Multi-moneda y multi-tenant (sociedad = tenant) desde el inicio.
7. API-first: la UI usa la misma API pública.

## Fuentes consultadas
- [Introducing the Service Layer Landscape](https://learning.sap.com/courses/leveraging-the-sap-business-one-service-layer/introducing-the-service-layer-landscape)
- [Exploring the Service Layer API Architecture](https://learning.sap.com/courses/leveraging-the-sap-business-one-service-layer/exploring-the-service-layer-api-architecture-and-capabilities)
- [B1 90 TB1300 (arquitectura de dos capas)](https://help.sap.com/doc/saphelpiis_hc_b1_image_repository_development_training_basic_b1_90_tb1300_01_pdf/9.0/en-US/B1_90_TB1300_01.pdf)
- [Working with SAP Business One Service Layer (PDF)](https://help.sap.com/doc/fc2f5477516c404c8bf9ad1315a17238/10.0/en-US/Working_with_SAP_Business_One_Service_Layer.pdf)
- [Service Layer API Reference](https://help.sap.com/doc/056f69366b5345a386bb8149f1700c19/10.0/en-US/Service%20Layer%20API%20Reference.html)
- [SAP Answers – POST UDO](https://answers.sap.com/questions/524759/b1-service-layer-post-udo.html)
- [Apideck – integration guide](https://www.apideck.com/blog/sap-business-one-api-integration-guide.md)
