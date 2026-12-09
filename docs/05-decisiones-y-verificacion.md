# 05 · Decisiones del proyecto y verificación contra la Guía de Usuario

**Fecha:** 2026-12-08 · Complementa y, donde hay conflicto, **reemplaza** lo dicho en los docs 01-04.

## 1. Decisiones confirmadas por el responsable del proyecto

| # | Tema | Decisión | Consecuencia |
|---|---|---|---|
| 1 | Tecnología del equipo | **C#** | Se confirma .NET/ASP.NET Core como backend. Ya no se evalúan Java/Node/Python como principales |
| 2 | País objetivo | **Perú** | Localización SUNAT obligatoria en el MVP (ver §4) |
| 3 | Distribución | **SaaS y on-premise** | Diseño multi-tenant **y** despliegue de instancia única desde el día 1; empaquetado en contenedores, sin dependencias de servicios propietarios de nube |
| 4 | Compatibilidad SAP | **Ninguna** | Aplicativo independiente: sin Service Layer/OData de SAP, sin importadores SAP, sin nombres de tabla `OINV`, etc. El modelo de datos es propio |
| 5 | Modelo de licencia | **Uso libre**, sin referencias de costo | Se eliminan del análisis las comparaciones de costo. Todo el stack debe ser de código abierto con licencia permisiva. **Pendiente:** elegir la licencia del producto (MIT, Apache-2.0, AGPL, etc.) |
| 6 | Fuente funcional | Guía de Usuario en `docs/Guia Usuario.pdf` | Ver §2 |

Consecuencia tecnológica de la decisión 5: se **excluyen componentes con licencia comercial** (p. ej., AG Grid Enterprise, Syncfusion, Telerik, DevExpress). Alternativas libres: TanStack Table/MUI X Community para rejillas, QuestPDF (verificar su licencia para uso libre/comunitario **[P]**) o alternativas con licencia MIT para PDF, ClosedXML (MIT) para Excel, OpenIddict (Apache-2.0) para autenticación.

## 2. Qué es realmente la guía proporcionada

**Documento:** *Guía de usuario para SAP Business One, Web Client*, 10.0 FP 2305, 22-06-2023, en español, unas 375+ páginas **[C, verificado en el archivo]**. Se extrajo el texto con `pdftotext` (con un aviso de filtro de cifrado "Crypt" que no impidió la lectura).

**Alcance real:** describe el **cliente web** (basado en SAP Fiori/SAPUI5), no el cliente de escritorio completo. Por tanto:
- **Sí cubre:** navegación, vistas de lista/detalle, documentos de ventas y compras, pagos, socios de negocio, artículos, operaciones de stock, producción, asientos, servicio, hojas de horas, análisis, administración, multi-sucursal, extensibilidad.
- **No cubre (o solo de pasada):** plan de cuentas, determinación de cuentas, costeo y valorización, banca y conciliación, MRP, activos fijos, periodos contables, autorizaciones detalladas, parametrización de impuestos, reportes financieros. La propia guía remite al cliente de escritorio ("trátela desde el cliente de SAP Business One") **[C]**.
- **Consecuencia:** las reglas **contables y de costeo siguen sin verificar**. Necesitamos además la *Guía del usuario del cliente de escritorio* (o la ayuda en línea) para esas áreas, o definirlas desde la normativa y práctica contable peruana (PCGE/NIIF), que es lo recomendable de todos modos **[I]**.

**Nota de propiedad intelectual:** el contenido de la guía es © SAP SE. Se usa como **referencia funcional** (qué hace el sistema); no se copiarán textos, imágenes, nombres de pantallas ni se reproducirá la interfaz.

## 3. Funcionalidades ahora **confirmadas [C-G]** por la guía

(C-G = confirmado en la Guía de Usuario Web Client 10.0 FP 2305.)

### 3.1 Estructura de la aplicación
- Aplicaciones agrupadas: Oportunidades, Ventas, Compras, Interlocutores comerciales, Pagos, Gestión de artículos, Operaciones de stock, Producción, Finanzas, Servicio, Recursos Humanos, Análisis, Administración **[C-G]**.
- Patrón de UI uniforme: **vista de lista** (vistas guardadas, filtros, agrupar, ordenar, exportar a Excel, vista de tabla/gráfico/tarjeta) y **vista detallada** (cabecera con KPIs y acciones, pestañas de contenido) **[C-G]**. Pantalla "Crear" separada.
- Vistas compartibles, guardables como mosaico en la página de inicio, envío por correo **[C-G]**.
- **Mapa de relaciones:** gráfico de flujo con documentos base, destino y de referencia, con sus estados **[C-G]**.
- **Modo de solo lectura**, y soporte táctil **[C-G]**.

### 3.2 Documentos de ventas
Ofertas · Pedidos · Entregas · Solicitudes de devolución · Devoluciones · Facturas · Abonos · Facturas de reserva, además de anticipos (vinculación de solicitudes/facturas de anticipo) **[C-G]**.
- **Copiar a:** pedido → entrega, factura o factura de reserva; factura → solicitud de devolución o abono; entrega/factura con lista de embalaje **[C-G]**.
- Pestañas: General, Contenido, Logística, Finanzas, Anexos, Campos definidos por el usuario **[C-G]**.
- **Clase de documento: Artículo o Servicio, y no se pueden mezclar en un mismo documento** (solución: definir el servicio como artículo) **[C-G]**.
- Líneas especiales de tipo **Texto** y **Subtotal** **[C-G]**.
- **Porte** por línea y de cabecera (activable por parametrización); **ganancia bruta** calculada según una lista de precios; **volumen y peso** **[C-G]**.
- Comentarios iniciales y finales que se imprimen **[C-G]**.
- Fechas: de entrega, de cancelación (por defecto 30 días tras la entrega), necesaria (por defecto la de entrega) **[C-G]**.
- **Barra de utilización del límite de crédito** del cliente (si está activado el control de límite de crédito); se muestra en rojo si el límite es 0 y el saldo > 0 **[C-G]**.
- Lista de embalaje (paquetes, artículos disponibles, borrar asignaciones); no se copia de la entrega a la factura **[C-G]**.
- Cancelar uno o varios documentos; requiere autorización específica "Cancelar otros documentos" **[C-G]**.
- Anexos: tamaño < 50 MB desde web; carpeta de anexos configurada por empresa, con carpeta por defecto por usuario **[C-G]**.

### 3.3 Documentos de compras
Solicitudes de compra · Solicitudes de pedido (ofertas) · Pedidos · Facturas de reserva de proveedores · **Pedidos de entrada de mercancías** · Solicitudes de devolución de mercancías · Devoluciones de mercancías · Facturas de proveedores · Abonos de compras; con anticipos **[C-G]**. (Nota: la guía nombra "Pedido de entrada de mercancías", que corresponde a la recepción de mercancía.)

### 3.4 Borradores y autorizaciones **[C-G]**
- Si un documento **dispara un proceso de autorización**, se graba como **documento preliminar (borrador)**; el usuario pasa a ser el *autor*.
- Los *autorizadores* ven sus pendientes en "Decisiones de autorización" (vista por defecto: *Mis solicitudes pendientes de aprobación*) y **autorizan o rechazan** una o varias a la vez.
- Se notifica al autor; éste puede **añadir** el documento ya aprobado, **actualizarlo** (reinicia el proceso), **cancelar** o **restaurar** el proceso.
- Documentos que admiten autorización: ofertas, pedidos, facturas de reserva, entregas, facturas, devoluciones, abonos, solicitudes de compra/pedido, pedidos de compra, entradas y salidas de mercancías, facturas de proveedor, abonos de compras y **pagos** (con vistas separadas).
- Requisito: el proceso de autorización está habilitado en la configuración.
- **Aún sin verificar:** la definición de las plantillas de autorización (condiciones, etapas) está en el cliente de escritorio **[P]**.

### 3.5 Interlocutores comerciales (socios de negocio) **[C-G]**
- Tipos: cliente, proveedor y **cliente potencial (lead)**; el saldo no aplica a leads.
- Cabecera: **Saldo de cuenta**, **Entregas pendientes** (aún no facturadas), **Pedidos pendientes**, **Saldo de cheques** (no depositados), **utilización del límite de crédito**.
- **Eliminar solo si no hay transacciones pendientes y el saldo es cero.**
- **Multimoneda:** un IC puede aceptar "todas las monedas", con moneda por defecto y monedas ocultas.
- Rango de fechas **activo/inactivo**; personas de contacto (incluye inactivas); **direcciones** múltiples (facturación, envío, pago) con "copiar en"; condiciones de pago y banco; banco propio y métodos de pago; pestaña Finanzas con subfichas General/Cuentas/Impuestos; **propiedades**; proyecto del IC; mensajes EDI (opcional); anexos; imagen.
- Acciones "Crear" desde el IC: actividad, oportunidad, llamada de servicio, documentos de marketing y pagos.
- **Actividades**; **números de catálogo de IC** (código del artículo en el catálogo del socio); **escaneo de tarjetas de presentación** para crear IC o contactos.

### 3.6 Pagos **[C-G]**
- **Cobros** y **Pagos**, cada uno **para un interlocutor comercial** o **para cuentas** (de mayor).
- Pestañas: General, Contenido (documentos o cuentas), **Medios de pago** (varios medios por pago, con totales), Referencia y resumen (incluye **gastos bancarios** en pagos a IC).
- **Pago centralizado entre sucursales:** permite pagar facturas de distintas sucursales en un solo pago; requiere activarlo por tipo de documento y definir una **cuenta de compensación** por sucursal.
- Cancelar pagos (con autorización), borradores y proceso de autorización propio.
- **Reglas de aplicación contable y de saldos: [P]** (no descritas en esta guía).

### 3.7 Artículos **[C-G]**
- Cabecera con imagen y cantidades **en stock, comprometida, pedida y disponible**.
- **Eliminar solo si no tiene transacciones.** Duplicar (con opción de no duplicar códigos de barras).
- **Gestión por: Ninguno, Números de serie, Lotes.**
- **Múltiples códigos de barras por unidad de medida**; el primero es el estándar.
- **Modelo de garantía:** para artículos con serie, al crear factura/entrega se crea **automáticamente un contrato de garantía** con la plantilla seleccionada.
- Pestañas: General, Logística, Compras, Ventas, Impuesto, Inventario (método de valoración y almacenes), Determinación de precios, Propiedades.
- **Precios por unidad de medida** cuando el grupo de UM no es manual.
- **Artículos alternativos** (con selección en documentos).
- Clases de artículo y servicio.

### 3.8 Operaciones de stock **[C-G]**
- **Salidas de mercancías** y **Entradas de mercancías** (ajustes sin documento comercial), con borradores y autorización.
- **Recuento de inventario:** estados *Pendiente* y *Cerrada*; tipos de recuento: **encargado individual**, **encargados múltiples** (individual, en equipo o combinación); recuento **por unidades de medida**; cantidad en almacén **en la fecha de recuento** (por fecha o por fecha y hora); el recuento se copia a la contabilización de stocks.
- La **valoración y los asientos** de estas operaciones **[P]**.

### 3.9 Producción **[C-G]**
- **Listas de materiales**; **Órdenes de fabricación** (en el Web Client solo lectura: ver/filtrar); **Entradas de producción** y **Salidas para producción** (creación y edición).
- Estados y flujo completo de la orden (planificada/liberada/cerrada), explosión de componentes y MRP: **no documentados en esta guía [P]**.

### 3.10 Finanzas **[C-G]**
- **Asientos manuales:** buscar, ver, crear, **cancelar** (solo los manuales con *Anular = No*) y **anular** (reversión); **series de numeración** filtradas por autorización de grupo de series y no bloqueadas, y por **indicador de periodo** según la fecha de contabilización; **impuestos automáticos** (genera la línea de impuesto al elegir cuenta e información fiscal; valor por defecto desde parametrización; no editable tras añadir); **impuestos diferidos** (no en todas las localizaciones).
- **Entrada de tipo de cambio.**
- Plan de cuentas, banca, periodos, activos fijos, informes financieros: **no están en el Web Client [P]**.

### 3.11 Servicio y RR. HH. **[C-G]**
- **Llamadas de servicio**, **tarjetas de equipo**, **base de conocimientos de soluciones**, **contratos de servicio** (con creación automática de contratos).
- **Hojas de horas de trabajo** (RR. HH.).

### 3.12 Análisis **[C-G]**
- **Diseñador de pantalla de resumen** (dashboards con filtros) y **Resumen general** (tarjetas con vistas predefinidas).
- **Consultas definidas por el usuario (UDQ):** crear/editar/copiar/borrar; compartidas con el cliente de escritorio; usables como fuente de listas y tarjetas.
- **Vistas de listas enlazadas** (relacionar filtros de datos maestros/documentos con vistas).
- **Exportar e importar vistas**.

### 3.13 Administración, multi-sucursal y extensibilidad **[C-G]**
- **Configuración:** pantallas de definición de datos de objeto (p. ej., grupos de clientes/proveedores) editables en tabla; acceso rápido "Definir nuevo" desde la lista desplegable de un campo; requiere autorización total.
- **Múltiples sucursales:** una sola base de datos con actividad por sucursal; asignación de sucursal en documentos de venta, análisis por sucursal, filtro de listas y **propiedad de datos por sucursal**.
- **UDF/UDT/UDO:** el Web Client **no** puede crearlos pero sí mostrarlos: UDF de cabecera y líneas en listas como columnas/filtros y en pestaña propia en el detalle.
- **Extensibilidad web:** extensiones con SAPUI5, React, Vue o Angular integradas como mosaicos, con API de Web Client y Service Layer.
- Aplicación para **Microsoft Teams** y **automatización inteligente** (buenas prácticas) **[C-G, solo existencia]**.

## 4. Localización Perú (requisito nuevo)

Todo lo siguiente es **[K/I]** y debe validarse con la normativa vigente de SUNAT y un contador antes de implementar. No lo cubre la guía.

| Área | Contenido probable |
|---|---|
| Comprobantes electrónicos | Factura, boleta de venta, nota de crédito, nota de débito, **guía de remisión remitente/transportista**, comprobante de retención y de percepción; formato **UBL 2.1** firmado digitalmente; envío por **SEE** (sistema del contribuyente), a través de **OSE/PSE** o directo a SUNAT (SOAP/API) con constancia de recepción (CDR); resumen diario de boletas; comunicaciones de baja |
| Identidad | RUC, DNI, CE, pasaporte; validación de RUC; consulta a padrón **[P]** |
| Impuestos | IGV (tasa vigente, verificar), ISC, ICBPER, exoneraciones/inafectas/exportación; **detracciones (SPOT)**, **retenciones y percepciones** |
| Contabilidad | **PCGE** (Plan Contable General Empresarial); **PLE**: libros electrónicos (Diario, Mayor, Compras, Ventas, Inventarios y Balances); declaraciones **PDT 621**, **PDT 601** **[P]** |
| Moneda | PEN y USD; **tipo de cambio SUNAT** (compra/venta) diario |
| Otros | Catálogos SUNAT (unidades, tipos de documento, motivos de nota, etc.); **ubigeo** (departamento/provincia/distrito); bancos; planilla/nómina queda **fuera** del alcance inicial |

**Decisión técnica pendiente:** emisión por OSE/PSE (menos riesgo, dependencia externa) o integración directa con SUNAT (más control, más trabajo). Dado que el producto es libre, conviene diseñar la emisión como **adaptadores intercambiables** (Puerto/Adaptador).

## 5. Impacto sobre los documentos 01-04
- **01:** las etiquetas [K] confirmadas arriba pasan a **[C-G]**: cadena de documentos y copia entre ellos, borradores, autorización, tipos de IC, reglas de eliminación, gestión por serie/lote, recuento, asientos manuales, multimoneda de IC, multi-sucursal, UDF, UDQ, mapa de relaciones. Siguen **[P]**: contabilización, costeo, banca, MRP, periodos, activos fijos.
- **02:** los nombres de tabla `O***` **no se adoptarán** (independencia). La arquitectura de SAP sirve solo como referencia de lecciones.
- **03:** C# queda decidido; se elimina la comparación de costos y se agrega la restricción de **solo componentes de licencia libre**; la elección de licencia del producto está pendiente.
- **04:** se agrega la **Fase de localización Perú dentro del MVP** y el empaquetado dual SaaS/on-premise (ver doc 04 actualizado).

## 6. Pendientes que necesito de usted
1. **Licencia del producto** (MIT, Apache-2.0, AGPL-3.0…). Afecta qué dependencias podemos usar.
2. **Fuente para contabilidad/costeo/banca/MRP:** ¿puede aportar la guía del cliente de escritorio, o aceptamos definirlas desde PCGE/NIIF y práctica peruana con asesoría contable?
3. **Tamaño del equipo y plazo** (no lo indicó) para recalibrar el calendario.
4. **Emisión electrónica:** ¿OSE/PSE (cuál) o SUNAT directo?
5. **Alcance del MVP:** propongo hasta cobros/pagos y banca básica **más** facturación electrónica SUNAT y PCGE/PLE básico.
6. **Idioma y marca:** NovaERP en español (Perú) como idioma principal, con i18n preparado.

---

# Segunda ronda (2026-12-08): respuestas y segundo manual

## 7. Respuestas recibidas
| # | Tema | Decisión | Consecuencia |
|---|---|---|---|
| 1 | Licencia de NovaERP | **MIT** | Solo dependencias **permisivas** (MIT, BSD, Apache-2.0). Se excluyen GPL/AGPL/LGPL con enlace estático y licencias con restricciones de uso o ingresos. **QuestPDF se descarta** (su licencia Community tiene condiciones por ingresos **[P: verificar]**); alternativas: PDFsharp/MigraDoc (MIT) o HTML→PDF con un motor de licencia permisiva. Verificar cada paquete NuGet/npm con una herramienta de auditoría de licencias en CI |
| 3 | Equipo | **Usted y yo (Claude)** | Equipo de 1 persona + asistente de IA. Se rehace el plan (§9) |
| 4 | Facturación electrónica | **A través de OSE**, sin proveedor aún; **se emulará un OSE** para desarrollo y pruebas | Puerto/adaptador `IOseGateway` con dos implementaciones: **OSE simulado** (propio, incluido en el repo) y, más adelante, el OSE real del proveedor elegido (§8) |
| 5 | Alcance del MVP | **Aceptado:** hasta cobros, pagos y banca básica, más SUNAT (vía OSE), PCGE y PLE básico | Ver §9 |

## 8. Diseño de la emulación de OSE (propuesta [I])
Qué debe hacer el emulador, a partir de mi conocimiento del flujo de SUNAT/OSE **[K, validar con la documentación del proveedor real y con los esquemas oficiales de SUNAT]**:
1. Recibir un comprobante **UBL 2.1 firmado (XMLDSig)**, normalmente empaquetado en un ZIP con nombre `RUC-TipoDoc-Serie-Número`.
2. **Validar**: nombre de archivo, esquema XSD de UBL, firma digital, reglas de negocio básicas (tipos de documento, catálogos, totales, IGV) y duplicados.
3. Devolver un **CDR** (constancia de recepción) en ZIP con código de respuesta: aceptado, aceptado con observaciones o rechazado, con la lista de errores.
4. Soportar el modo **asíncrono** de resúmenes diarios y comunicaciones de baja (envío → ticket → consulta de estado).
5. Permitir **inyectar fallos** (timeout, rechazo, observaciones, caída del servicio) para probar reintentos y contingencia.
6. Usar un **certificado de prueba autofirmado**; los certificados reales se gestionan como secretos del tenant.

Ubicación: proyecto aparte `tools/OseEmulator` (no forma parte del producto en producción). Limitación a declarar: **un emulador no prueba la conformidad real**; antes de producción hay que homologar con el OSE elegido y con el ambiente de pruebas de SUNAT.

## 9. Segundo manual aportado: `fc_101_win_user_es.pdf`
**No sirve para este análisis.** Es el *Manual de usuario de SAP Financial Consolidation 10.1 SP09* (2024-05-11, español, ~52 000 líneas de texto extraído). Es otro producto, destinado a la **consolidación financiera de grupos de empresas**, y **no menciona SAP Business One** (0 coincidencias). Tampoco documenta costeo ni valorización de inventario (0 coincidencias de FIFO/precio medio). Por tanto, **contabilidad, costeo y banca de Business One siguen sin fuente**.

Uso posible: solo como referencia futura si NovaERP añade un módulo de **consolidación de grupos** (fuera de alcance actual).

**Plan para las áreas sin fuente [I]:**
- **Contabilidad:** definirla desde **PCGE/NIIF**, normativa tributaria peruana y práctica contable estándar (partida doble, mayor, balance de comprobación, estados financieros), validada por un contador.
- **Costeo de inventario:** implementar **costo promedio ponderado** primero (es el método habitual en Perú **[K]**, validar con contador), luego FIFO; **PEPS/FIFO y promedio son los admitidos por la normativa tributaria** peruana **[K, validar]**; el costo estándar queda opcional.
- **Banca:** flujo propio (cuentas bancarias, depósitos, transferencias, conciliación contra extracto) diseñado desde la práctica; formato de extractos y archivos bancarios por banco **[P]**.
- Si más adelante consigue la **Guía del cliente de escritorio de SAP Business One** (o acceso a una instancia demo), la usaremos para contrastar.

## 10. Plan recalibrado para 1 persona + asistente de IA [I, confianza baja]
Lo que cambia respecto del plan original (doc 04), pensado para 5-6 personas:
- **No hay QA ni analista dedicados:** la calidad se apoya en **pruebas automáticas desde el primer día** (dominio, integración con PostgreSQL real, escenarios de negocio) y en CI. Es obligatorio, no opcional.
- **Revisión contable externa:** necesitará al menos **un contador** que valide asientos, PCGE, costos y PLE (puede ser consulta puntual).
- **Trabajo por rebanadas verticales** (de la base de datos a la pantalla) y entregables pequeños y demostrables; nada de capas completas por adelantado.
- **Alcance del MVP recortado a lo mínimo vendible**, y todo lo demás al backlog:

| Orden | Rebanada | Contenido mínimo |
|---|---|---|
| 0 | Cimientos | Repositorio, solución .NET modular, CI (build, pruebas, auditoría de licencias), PostgreSQL en contenedor, ADRs, esqueleto React, docker-compose |
| 1 | Plataforma | Tenants/empresas, usuarios, roles/permisos, auditoría, series de numeración, monedas y tipo de cambio, parámetros |
| 2 | Contabilidad | PCGE inicial, asientos manuales, motor de contabilización, periodos, mayor, balance de comprobación |
| 3 | Maestros | Socios de negocio (con RUC/DNI), artículos y servicios, almacenes, impuestos peruanos, listas de precios |
| 4 | Inventario | Entradas/salidas, costo promedio, kardex, recuento |
| 5 | Ventas | Cotización → Pedido → Entrega → Factura/Boleta → Nota de crédito/débito; borradores; trazabilidad |
| 6 | Facturación electrónica | UBL 2.1, firma, adaptador `IOseGateway`, **emulador OSE**, CDR, resumen diario, representación impresa PDF |
| 7 | Compras | Pedido → Recepción → Factura de proveedor → Nota de crédito |
| 8 | Cobros, pagos y banca básica | Aplicación a documentos, pagos a cuenta, cuentas bancarias, conciliación simple |
| 9 | Libros y reportes | PLE (Ventas, Compras, Diario, Mayor), estados de cuenta, antigüedad de saldos, kardex |
| 10 | Empaquetado | Imágenes Docker, instalador on-premise, aprovisionamiento SaaS |

**Calendario orientativo:** con dedicación sostenida de una persona más asistencia de IA, **~9-14 meses** hasta completar el MVP; **no es una promesa**. La incertidumbre principal es su disponibilidad semanal y las validaciones contables/tributarias. Propongo **recalibrar después de la rebanada 1** midiendo el ritmo real.

**Aprobaciones, producción/MRP, CRM, servicio, activos fijos y RR. HH. quedan fuera del MVP** (post-MVP, en ese orden de prioridad).

## 11. Qué puedo empezar ahora
Con las decisiones ya cerradas, la **Rebanada 0 (Cimientos)** no tiene bloqueos:
1. Crear la solución .NET (monolito modular), proyecto de pruebas y de arquitectura.
2. `docker-compose` con PostgreSQL, API y frontend.
3. Pipeline de CI con auditoría de licencias (MIT).
4. ADRs: monolito modular, PostgreSQL, multi-tenant, `Money` con decimales, `IOseGateway`.
5. Archivo `LICENSE` MIT y `CONTRIBUTING`/convenciones.

**Pendientes antes de la Rebanada 2:** contador de referencia para validar PCGE y asientos; decidir el esquema multi-tenant exacto (una BD por tenant vs. `tenant_id`).

---

# Tercera ronda (2026-12-08): alcance ampliado del MVP

## 12. Decisión
**El MVP incluye** además de lo ya acordado: **aprobaciones, producción/MRP, CRM (oportunidades y actividades), servicio, activos fijos y RR. HH.** Esto **reemplaza** el recorte de §10 ("quedan fuera del MVP"). Lo demás de §10 (equipo 1 persona + IA, MIT, OSE emulado, pruebas automáticas desde el día 1) se mantiene.

## 13. Alcance MVP completo
Plataforma · Contabilidad (PCGE) · Maestros · Inventario · Ventas · Facturación electrónica (OSE emulado) · Compras · Cobros/pagos/banca básica · Libros y reportes (PLE) · **Aprobaciones · CRM · Servicio · Producción/MRP · Activos fijos · RR. HH.** · Empaquetado SaaS/on-premise.

## 14. Fuente disponible por módulo nuevo
| Módulo | Fuente | Confianza para definir reglas |
|---|---|---|
| Aprobaciones | Guía Web Client §3.4 (flujo autor/autorizador, borradores, tipos de documento) | **Media**: el flujo está confirmado; el **motor de plantillas y condiciones** no |
| CRM (oportunidades, actividades) | Guía Web Client (actividades, oportunidades) | Media |
| Servicio (llamadas, tarjetas de equipo, base de conocimientos, contratos, garantía automática) | Guía Web Client §3.11 | **Media-alta** |
| Producción | Guía Web Client: listas de materiales, entradas y salidas de producción; órdenes solo lectura | **Baja**: falta ciclo de vida de la orden, costeo de producción, variaciones |
| MRP | **Ninguna** | **Muy baja**: se diseña desde práctica estándar (MRP clásico: necesidades brutas/netas, lead time, lote, stock de seguridad) |
| Activos fijos | **Ninguna** | **Baja**: se define desde NIIF/NIC 16 y normativa tributaria peruana (tasas máximas de depreciación **[P: verificar con contador]**) |
| RR. HH. | Guía Web Client: solo **hojas de horas de trabajo** | Baja. **Ver pregunta abajo sobre planilla** |

Los módulos sin fuente (MRP, activos fijos, costeo de producción) requerirán **asesoría especializada** y prototipos validados con usted, además del contador.

## 15. Impacto en el calendario [I, confianza baja]
El plan de §10 (9-14 meses) **ya no aplica**. Con el alcance completo, una persona + asistente de IA:
- Estimación orientativa: **~20-30 meses** hasta completar todo el MVP, según su dedicación semanal.
- El riesgo principal es el **tiempo de validación** (contador, tributario, procesos de producción), no la escritura de código.
- Mitigación: **hitos internos entregables** en orden de dependencia, para tener algo usable y probado cada pocos meses, aunque el "MVP" completo se declare al final.

## 16. Orden de implementación revisado (por dependencias)
| Hito | Rebanadas |
|---|---|
| H0 | Cimientos |
| H1 | Plataforma (incluye diseño del **motor de aprobaciones** y de **campos definidos por el usuario**, porque todo documento los usa) |
| H2 | Contabilidad PCGE |
| H3 | Maestros (socios, artículos, almacenes, impuestos) y **CRM base** (actividades, oportunidades) |
| H4 | Inventario con costo promedio |
| H5 | Ventas + **aprobaciones aplicadas a documentos** |
| H6 | Facturación electrónica con OSE emulado |
| H7 | Compras |
| H8 | Cobros, pagos y banca básica |
| H9 | Libros (PLE) y reportes base |
| H10 | **Activos fijos** (depende de contabilidad y compras) |
| H11 | **Producción y MRP** (depende de inventario, compras y costeo) |
| H12 | **Servicio** (contratos, garantías, tarjetas de equipo; depende de ventas e inventario) |
| H13 | **RR. HH.** (alcance a confirmar) |
| H14 | Dashboards, consultas guardadas, empaquetado SaaS/on-premise, endurecimiento |

Notas de dependencia: aprobaciones y campos definidos por el usuario se construyen **temprano** como mecanismos transversales; producción/MRP exige costeo de inventario estable; activos fijos exige contabilidad y compras; servicio exige ventas e inventario (garantía automática por número de serie).

## 17. Pregunta abierta sobre RR. HH.
En Business One, RR. HH. es básico (ficha de empleado, ausencias y **hojas de horas**) y **no incluye planilla** **[K; la guía Web Client solo confirma hojas de horas]**. En Perú la planilla (PLAME, T-Registro, CTS, gratificaciones, ESSALUD/AFP-ONP) es compleja y por sí sola equivale a otro producto. **Supuesto actual:** RR. HH. = empleados, contratos básicos, ausencias y hojas de horas, **sin planilla**. Si requiere planilla peruana, hay que agregarla como módulo propio y el calendario crece de forma importante.

---

# Cuarta ronda (2026-12-08): planilla peruana incluida

## 18. Decisión
**RR. HH. incluye planilla peruana** dentro del MVP. Reemplaza el supuesto de §17 (sin planilla). Se trata como **módulo propio (`Payroll`)** separado de RR. HH. básico (empleados, ausencias, hojas de horas).

## 19. Alcance probable de la planilla [K: conocimiento general, TODO a validar con un laboralista/contador y la normativa vigente]
No hay fuente en las guías aportadas. Los datos numéricos (tasas, topes, remuneración mínima, UIT) **no se fijan aquí**: serán **tablas parametrizables con vigencia**, cargadas y validadas por un especialista.

| Área | Contenido |
|---|---|
| Datos laborales | Trabajador, contrato, cargo, **régimen laboral** (general, MYPE y otros **[P]**), tipo de trabajador, sueldo, asignación familiar, jornada, centro de costo, derechohabientes |
| Sistema previsional | **AFP** (aporte, seguro, comisión según AFP) u **ONP**; traslados |
| Aportes del empleador | **EsSalud**, SCTR, seguro de vida u otros **[P]** |
| Conceptos remunerativos | Haber básico, horas extras, comisiones, bonos, vacaciones, licencias, subsidios (maternidad, enfermedad), faltas y tardanzas |
| Beneficios | **Gratificaciones** (julio y diciembre) con bonificación extraordinaria, **CTS** (mayo y noviembre) con depósito en entidad, **vacaciones** (devengo y goce), **utilidades** (si aplica) |
| Impuestos | **Renta de quinta categoría** (proyección anual, retenciones mensuales, certificado de retenciones) |
| Liquidación | **Liquidación de beneficios sociales** por cese |
| Obligaciones SUNAT/MTPE | **T-Registro** y **PLAME** (declaración mensual, antes PDT 601), **boleta de pago electrónica**, **PDT/ PLAME de CTS/gratificaciones**, libro de planillas electrónico **[P: confirmar los formatos y medios vigentes]** |
| Pagos | Archivo de abono en cuenta por banco, depósito de CTS, pago de AFP vía AFP Net y de ONP/EsSalud **[P]** |
| Contabilidad | **Asiento de planilla** por centro de costo (cuentas del PCGE, clase 62, 40, 41, etc. **[P: validar con contador]**), provisiones mensuales de CTS, gratificaciones y vacaciones |
| Control | Cierre de periodo de planilla, recálculo, auditoría de cambios, aprobaciones (reusar motor de aprobaciones) |

**Principios de diseño [I]:**
1. **Motor de conceptos configurable** (ingresos, descuentos, aportes) con fórmulas y vigencias, no cálculos fijos en el código.
2. **Tablas paramétricas con vigencia** (UIT, RMV, tasas AFP/ONP/EsSalud, tramos de renta, topes) editables por usuario autorizado y con histórico.
3. **Cálculo reproducible:** cada planilla guarda las reglas y parámetros con los que se calculó.
4. **Casos de prueba basados en ejemplos oficiales y de contadores** para cada concepto (golden tests).
5. **Datos personales sensibles:** cifrado, permisos estrictos y cumplimiento de la **Ley de Protección de Datos Personales (Ley 29733)** **[K, validar]**; esto es requisito previo del módulo.

## 20. Riesgos nuevos
| # | Riesgo | Prob. | Impacto | Mitigación |
|---|---|---|---|---|
| R15 | La normativa laboral y los formatos PLAME/T-Registro cambian con frecuencia | Alta | Alto | Parámetros con vigencia; adaptadores de exportación; revisión semestral por especialista |
| R16 | Errores de cálculo con consecuencias legales y económicas para los trabajadores | Media | **Muy alto** | Golden tests; piloto en paralelo con la planilla actual del usuario; aprobación y simulación antes del cierre |
| R17 | Falta de fuente: nadie en el equipo conoce el detalle laboral | Alta | Alto | Laboralista/contador de referencia **desde el inicio del módulo**, no al final |
| R18 | Protección de datos personales | Media | Alto | Cifrado, auditoría de acceso, roles específicos, política de retención |

## 21. Impacto en el plan
- **Nuevo hito H13 `Payroll`**, después de contabilidad (H2), bancos (H8) y RR. HH. básico, y reusando aprobaciones (H1/H5). RR. HH. básico pasa a ser H13a y planilla H13b.
- **Calendario [I, confianza baja]:** la planilla agrega **~6-10 meses**, para un total orientativo de **~26-40 meses** hasta completar el MVP, con una persona más asistencia de IA. Necesita revisar esta cifra después de los dos primeros hitos.
- **Sugerencia:** si necesita una versión usable antes, se puede **desplegar por hitos**: el MVP "completo" se declara al final, pero cada hito se prueba con datos reales.

## 22. Pendientes para empezar planilla (no bloquean la Rebanada 0)
1. Contacto con un **laboralista o contador** con experiencia en planillas peruanas.
2. ¿Qué **regímenes laborales** debe soportar primero (general, MYPE, otros)?
3. ¿Cantidad aproximada de trabajadores por empresa cliente (afecta rendimiento y diseño)?
4. ¿Hay una planilla actual (Excel/otro sistema) contra la cual se pueda **calcular en paralelo** para validar?
