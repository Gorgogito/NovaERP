# 01 · Análisis funcional de SAP Business One (referencia para NovaERP)

**Fecha:** 2026-12-08 · **Estado:** borrador para revisión

## 0. Metodología y niveles de confianza

La investigación web de esta sesión fue limitada (3 búsquedas: arquitectura/APIs, módulos, Service Layer/UDF/UDO). Gran parte del detalle funcional proviene de conocimiento general del producto, no de una relectura de la documentación oficial. Cada afirmación lleva una etiqueta:

| Etiqueta | Significado |
|---|---|
| **[C]** | Confirmado en una fuente consultada en esta sesión (ver sección Fuentes) |
| **[K]** | Conocimiento general del producto, sin re-verificar en esta sesión. Validar contra la Guía del Usuario oficial antes de convertirlo en requisito |
| **[I]** | Inferido o propuesto por mí; no es una afirmación sobre SAP |
| **[P]** | Pendiente de investigación |

Aviso: el alcance exacto cambia entre versiones (9.x, 10.0 FPxxxx, versiones 10.0 recientes en HANA/SQL Server). Hay que fijar una versión de referencia **[P]**.

## 1. Visión del producto

SAP Business One es un ERP para pyme, de una sola base de datos por sociedad (empresa) **[K]**. Cubre finanzas, ventas, compras, inventario, producción/MRP, banca, CRM básico, proyectos, servicio, RR. HH. limitado y reportes. Wikipedia habla de unos 15 módulos funcionales y cita como más usados Financials, Sales Opportunities, Sales A/R, Purchasing A/P, Business Partners, Banking e Inventory **[C]**. El módulo CRM se presenta como una agrupación de usabilidad sin funciones propias nuevas **[C, fuente secundaria]**.

Menú principal clásico **[K]**: Administración · Finanzas · Oportunidades · Ventas A/R · Compras A/P · Socios de negocios · Banco · Gestión de artículos · Recursos · Producción · MRP · Servicio · RR. HH. · Proyectos · Informes.

## 2. Módulos y funcionalidades

### 2.1 Administración
- **Inicialización del sistema [K]:** selección de sociedad, parámetros generales (decimales, formatos, moneda local/sistema, periodo contable, método de costeo por defecto), numeración de series de documentos, plantillas de impresión, textos de documentos, idiomas.
- **Gestión de usuarios y autorizaciones [K]:** usuarios, autorizaciones por objeto/pantalla (Sin permiso / Solo lectura / Total), autorizaciones de datos (por almacén, por dimensión), límites de documento (importe máximo por usuario).
- **Definiciones [K]:** monedas y tipos de cambio, condiciones de pago, formas de pago, grupos de socios, grupos de artículos, almacenes, listas de precios, códigos de impuesto, grupos de impuestos, plazos de entrega, cuentas de mayor por defecto, transportistas.
- **Campos y tablas definidos por el usuario (UDF/UDT/UDO) [C]:** se pueden crear mediante Service Layer (`UserFieldsMD`, `UserTablesMD`, `UserObjectsMD`); el soporte de metadatos UDF/UDT/UDO está en el Service Layer desde la v1.2 **[C]**.
- **Alertas y mensajes [K]:** alertas por eventos (límite de crédito superado, vencimientos, stock mínimo) y mensajería interna.
- **Importación/exportación [K]:** asistente de importación de datos (Data Import/Export) para maestros y documentos.
- **Motor de aprobaciones [K]:** plantillas de autorización con etapas, por tipo de documento y condiciones (importe, usuario, etc.). Ver §4.

### 2.2 Finanzas (Financials)
- **Plan de cuentas [K]:** jerarquía de cuentas con niveles, tipo (activo, pasivo, ingresos, gastos), cuentas de título vs. activas, moneda de cuenta, cuentas de control.
- **Asientos contables [K]:** asiento manual, asiento recurrente, reversión, asiento por plantilla, **asientos automáticos** generados por cada documento de marketing y por pagos.
- **Determinación de cuentas [K]:** cuentas por defecto por grupo de artículo/almacén/socio (ingresos, costo de ventas, inventario, variación de precio, etc.).
- **Dimensiones de costos [K]:** centros de costo, hasta 5 dimensiones y reglas de distribución.
- **Presupuestos [K]:** presupuesto por cuenta y periodo, con avisos o bloqueos al exceder.
- **Cierre de periodo [K]:** periodos contables con estados (abierto, bloqueado para ventas/compras, cerrado), asiento de cierre.
- **Conciliación [K]:** conciliación interna de cuentas y de socios de negocio (partidas abiertas).
- **Multimoneda [K]:** cada documento en moneda de socio, local y sistema; revaluación de moneda extranjera.
- **Impuestos [K]:** definición de códigos de impuesto, retenciones (WTax), localizaciones por país. **La localización (SUNAT, SAT, DIAN, AFIP…) es un requisito separado [P]**.
- **Activos fijos [K]:** ficha de activo, grupos, depreciación mensual/anual, alta/baja/venta.
- **Informes financieros [K]:** balance de comprobación, mayor, balance general, estado de resultados, flujo de caja, informes con plantillas editables.

### 2.3 Socios de negocios (Business Partners)
- **Datos maestros [K]:** clientes, proveedores y leads en la misma tabla maestra con un tipo; direcciones de facturación/entrega múltiples, personas de contacto, grupos, condiciones de pago, límite de crédito y de compromiso, lista de precios, cuentas de control, datos bancarios, impuestos, propiedades (hasta 64 etiquetas) **[K]**.
- **Cuentas de saldo [K]:** cuenta de control del socio (por cobrar/por pagar) y saldo por moneda.
- **Actividades [K]:** llamadas, reuniones, tareas y notas vinculadas a socios y oportunidades.
- **Informes [K]:** antigüedad de saldos, estado de cuenta, historial de transacciones, análisis de crédito.

### 2.4 Oportunidades (Sales Opportunities)
- Embudo de ventas por etapas, probabilidad, importe esperado, competidores, responsable, generación de cotización desde la oportunidad **[K]**.
- Informes: pipeline por etapa, por empleado, tasa de éxito **[K]**.

### 2.5 Ventas – A/R
Cadena de documentos **[K]**:

```
Cotización -> Pedido de venta -> Entrega -> Factura de deudores -> Cobro
                    |                |              |
                    |                |              +-> Nota de crédito
                    |                +-> Devolución
                    +-> Anticipo (factura de anticipo)
```
- **Cotización (Sales Quotation):** no afecta stock ni contabilidad; vencimiento; puede copiarse a pedido/entrega/factura.
- **Pedido (Sales Order):** compromete stock (campo *Comprometido*); permite entregas parciales y estados abierto/cerrado.
- **Entrega (Delivery):** reduce stock físico, asiento de costo de ventas; vinculada a lotes/series.
- **Devolución (Return)** y **Nota de crédito (A/R Credit Memo)**; **Factura de reserva (reserve invoice)** y **Factura de anticipo (Down Payment)** **[K]**.
- **Factura de deudores (A/R Invoice):** asiento contable; puede entregar mercancía (si no hay entrega previa) o solo servicios.
- **Cobros (Incoming Payments):** efectivo, cheque, transferencia, tarjeta; aplicación a facturas, pagos parciales, pagos a cuenta; asistente de pagos en lote.
- **Copiar de/hacia [K]:** el principio central es que cada documento **referencia al documento base** (campos BaseType/BaseEntry/BaseLine); la cantidad abierta se calcula sobre las líneas.
- **Precios [K]:** listas de precios, precios especiales por socio, precios por periodo y cantidad, descuentos de líneas/jerárquicos, grupos de descuento.
- **Entregas, comisiones, margen bruto, ítems de servicio, ítems de texto, líneas alternativas, impresión de documentos, borradores (draft) [K].**

### 2.6 Compras – A/P
Espejo de ventas **[K]**: solicitud de compra → petición de oferta → pedido de compra → entrada de mercancía (GRPO) → factura de acreedores → pago saliente, con devolución de mercancía y nota de crédito. Incluye factura de costos de importación (landed costs), pagos salientes, asistente de pagos (lote con selección por vencimiento) **[K]**, y recomendaciones de compra desde MRP **[K]**.

### 2.7 Banca (Banking)
Cobros y pagos, depósitos de cheques y efectivo, remesas, conciliación bancaria con extracto (importación manual o con reglas), cuentas bancarias de la sociedad, asistente de pagos con generación de archivos bancarios (formato según país) **[K]**.

### 2.8 Gestión de artículos e inventario
- **Datos maestros de artículo [K]:** código, descripción, grupo, unidad de medida y grupos de UoM, códigos de barras, fabricantes, proveedor preferente, gestión por lote/serie/ninguno, método de valoración (media móvil, FIFO, estándar, serie), por almacén (stock mínimo/máximo, cuentas), tipos: inventario, servicio, activo fijo, mano de obra, viaje.
- **Almacenes y ubicaciones [K]:** almacenes múltiples; ubicaciones (bins) opcionales; lotes y series con trazabilidad.
- **Transacciones [K]:** entrada, salida y transferencia de stock; recuento y ajuste de inventario (contabilización por diferencia), revaloración de inventario, solicitud de transferencia.
- **Costeo [K]:** media móvil, estándar y FIFO; asiento a cuentas de inventario/costo/variación.
- **Informes [K]:** estado de stock, auditoría de stock, informe de valoración, análisis de actividad de artículos, informe de lote/serie.
- **Precios y listas [K]:** ver §2.5.

### 2.9 Producción y MRP
- **Lista de materiales (BOM) [K]:** tipos producción, venta, ensamblaje, plantilla; multinivel; componentes con backflush.
- **Orden de fabricación [K]:** estados Planificada → Liberada → Cerrada/Cancelada; emisión de componentes, recepción del producto terminado, costeo de la orden; posibles variaciones.
- **MRP [K]:** asistente en pasos (escenario, selección de artículos, parámetros de horizonte, política de pedido/lote mínimo, plazos), resultado: recomendaciones de compra y producción convertibles a documentos.
- **Pronósticos [K]:** pronóstico de demanda (input al MRP).
- **Recursos y capacidad [K]:** gestión de recursos (maquinaria/mano de obra) con capacidad limitada. **Alcance exacto [P]**.

### 2.10 Servicio (Service)
Llamadas de servicio, contratos, tarjetas de equipo del cliente, base de conocimiento, colas, soluciones **[K]**.

### 2.11 Recursos humanos
Ficha de empleado, ausencias de equipo, solo datos básicos; **no hay nómina** nativa en el núcleo (se cubre con localización o terceros) **[K]**.

### 2.12 Proyectos
Gestión de proyectos con etapas, tareas y vinculación de documentos y costos por proyecto **[K]**. **Profundidad [P]**.

### 2.13 Informes, consultas y dashboards
- **Informes estándar [K]:** por módulo (ver arriba), diseñables en **Crystal Reports** **[K]** y plantillas de impresión (PLD) **[K]**.
- **Query Manager / Query Generator [K]:** consultas SQL guardadas por usuarios, parametrizables; los **Formatted Searches** permiten rellenar campos con consultas **[K]**.
- **Drag & Relate [K]:** navegación entre objetos relacionados por arrastre (cliente → facturas).
- **Cockpit [K]:** panel de control personal con widgets/KPI, parte del cliente desktop.
- **Analytics / Pervasive [K]:** Intelligent Enterprise / SAP Analytics en HANA (versión HANA). **Detalle de qué incluye cada edición [P]**.
- **Alertas y Reportes de interfaz web [K]:** versión Web Client con dashboards.

## 3. Reglas de negocio y validaciones representativas

Todas **[K]** salvo indicación, y todas deben validarse contra la guía de usuario o en una instancia de prueba **[P]**.

| Área | Regla |
|---|---|
| Documentos | Un documento cerrado/cancelado no se edita; sólo se anula con un documento inverso. Un documento "copiado a" actualiza la cantidad abierta del base. |
| Inventario | Impedir stock negativo según configuración (por almacén/artículo/global: bloquear o avisar). |
| Lote/Serie | Cantidad de líneas debe coincidir con la suma de lotes/series asignados. |
| Crédito | Al superar el límite de crédito o de compromiso del cliente, el sistema avisa y puede exigir autorización. |
| Contabilidad | Todo asiento debe cuadrar (debe = haber); no se contabiliza en cuentas de título ni en periodos cerrados. |
| Periodos | Bloqueo por periodo y por módulo (ventas/compras/mayor). |
| Precios | Orden de precedencia: precio especial por socio > lista de precios > precio base; descuentos acumulativos o no según configuración. |
| Pagos | La suma aplicada no puede exceder el saldo del documento; los pagos a cuenta generan saldo sin aplicar. |
| Datos maestros | Un artículo/socio con transacciones no se borra; se desactiva ("Frozen"/"Inactive") o se fusiona. |
| Aprobaciones | Si el documento cumple los criterios de una plantilla, se guarda como borrador pendiente y no se contabiliza hasta aprobación. |
| Series | Numeración por serie y periodo; no se reutilizan números. |

## 4. Flujos de trabajo y aprobaciones

- **Procedimiento de autorización [K]:** plantilla = {usuarios originadores, documentos aplicables, etapas con N aprobadores y mínimo requerido, condiciones (importe, descuento, margen, límite de crédito, etc.)}. El documento va a la bandeja de aprobación; el resultado es *aprobado / rechazado*; al aprobar el originador lo contabiliza (o se convierte automáticamente).
- **Alertas [K]:** mensajes del sistema con consultas programadas.
- **Borradores [K]:** cualquier documento puede guardarse como borrador sin efectos contables.
- **Workflow avanzado:** el motor de flujos de trabajo de SAP Business One, si existe más allá de aprobaciones y alertas, queda **[P]**.

## 5. Seguridad: usuarios, roles y permisos

- Usuario individual con autorizaciones por **objeto** (Sin permiso/Lectura/Completo) y **no por rol** en el cliente clásico **[K]**; en el Web Client se manejan "grupos de autorización" **[P]**.
- Autorizaciones de datos por almacén y por dimensión (restricción de lectura) **[K]**.
- Límites de importe por usuario y por tipo de documento **[K]**.
- Usuario "superusuario" con acceso total **[K]**.
- Registro de cambios (log de auditoría) por objeto: ver análisis técnico (doc 02).
- **[I]** NovaERP debería mejorar con RBAC real (roles, permisos por acción y por dato), y separación de funciones (SoD).

## 6. Integraciones

- **Service Layer (REST/OData)** **[C]**, DI API, DI Server (SOAP; descrito como en soporte pasivo) **[C]**, B1 Integration Framework (B1iF) **[C]**, Web Services B1WS **[C, fuente secundaria]**.
- Add-ons con UI API **[K]**.
- Conectores a eCommerce, CRM, EDI, BI, correo, Excel, MS Office **[K]**; Marketplace de socios.
- **Localizaciones fiscales** (facturación electrónica por país) mediante add-ons de partners **[K]**.

## 7. Configuración y personalización

Campos de usuario (UDF) en casi todos los objetos; tablas de usuario (UDT); objetos de usuario (UDO) con formularios automáticos **[C]**; Formatted Searches; Queries; PLD/Crystal para impresión; plantillas de aprobación; SDK para add-ons **[K]**; Reglas de validación mediante Transaction Notification (stored procedure `SBO_SP_TransactionNotification`) **[K]**.

## 8. Mapa de prioridades para NovaERP (propuesta [I])

| Prioridad | Módulo | Motivo |
|---|---|---|
| P0 | Administración, usuarios, series, monedas, UDF | Base de todo |
| P0 | Finanzas (plan, asientos, periodos) | Todo documento contabiliza |
| P0 | Socios de negocio, Artículos/Almacenes | Maestros |
| P1 | Ventas A/R, Compras A/P, Inventario | Núcleo operativo |
| P1 | Cobros/pagos, Banca básica | Cierre del ciclo |
| P2 | Aprobaciones, Informes, Dashboard | Control |
| P3 | Producción/MRP, Oportunidades, Proyectos | Valor agregado |
| P4 | Servicio, Activos fijos, RR. HH. | Ampliación |

## Fuentes consultadas
- [Introducing the Service Layer Landscape (SAP Learning)](https://learning.sap.com/courses/leveraging-the-sap-business-one-service-layer/introducing-the-service-layer-landscape)
- [SAP Business One – Wikipedia](https://en.wikipedia.org/wiki/SAP_Business_One)
- [Working with SAP Business One Service Layer (PDF)](https://help.sap.com/doc/fc2f5477516c404c8bf9ad1315a17238/10.0/en-US/Working_with_SAP_Business_One_Service_Layer.pdf)
- [SAP Help – Modules tab](https://help.sap.com/saphelp_sbo91/helpdata/en/45/10027ecf465d7ae10000000a11466f/content.htm)
- [SEIDOR – key modules](https://www.seidor.com/en-gb/blog/what-key-modules-sap-business-one)
