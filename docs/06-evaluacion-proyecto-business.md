# 06 · Evaluación del proyecto existente `D:\ProjectsIA\Business`

**Fecha:** 2026-12-08 · Revisión de **solo lectura** (no se modificó nada en `Business`). Revisado: README, solución, estructura, `docs/facturacion-electronica-simulada.md`, `PlanillaService`, `BeneficioSocialService`, entidad `Trabajador`, `LibroContableService`, semillas de datos. **No se ejecutó el proyecto ni sus pruebas**, así que lo siguiente describe el código, no su comportamiento.

## 1. Qué es
ERP en **.NET 10 + ASP.NET Core + EF Core + SQL Server**, con frontend **Blazor Server + MudBlazor**, JWT, FluentValidation, pruebas xUnit/Moq/FluentAssertions. Capas: Domain / Application / Infrastructure / Persistence / API, más Web y Tests. Multiempresa (`EmpresaId`, `ITenantEntity`), auditoría, correlativos, 36 controladores y ~40 servicios.

## 2. Qué ya tiene (según el código y los nombres de entidades/servicios)
| Área | Hallazgo | Relevancia para NovaERP |
|---|---|---|
| Seguridad | Usuarios, roles, permisos, menús dinámicos, JWT, auditoría | Reutilizable como diseño de referencia |
| Maestros | Clientes, proveedores, productos, categorías, almacenes, sucursales, empresas | Referencia |
| Inventario | Stock, movimientos, servicio de inventario | Referencia; **método de costeo no revisado** |
| Ventas | Cotizaciones, pedidos, facturas, **notas de venta (crédito/débito)**, **guías de remisión** | Referencia |
| Compras | Órdenes de compra, recepciones | Referencia |
| **Facturación electrónica** | **Simulador de OSE** (`OseSimuladoClient`, `IOseSimuladoClient`): factura, boleta, NC, ND, guía, **resumen diario** y **comunicación de baja** asíncronos con ticket, escenarios forzables, códigos `SIM-` | **Muy relevante**: es justo el emulador que usted quería. Declara con honestidad que **no genera UBL 2.1 válido ni firma** |
| Finanzas | CxC, CxP, cobros, pagos | Referencia |
| Contabilidad | Plan de cuentas **PCGE** sembrado (parcial), asientos automáticos, **configuración de cuentas por concepto**, mayor, balance de comprobación, estados financieros | Referencia valiosa; falta ver cobertura y validación contable |
| **Producción** | Recetas (BOM), órdenes de fabricación | Referencia; **MRP no encontrado** |
| **RR. HH. / Planilla** | Trabajador, concepto de planilla, planilla, boleta por trabajador, **tasas AFP**, **beneficios sociales** (CTS, gratificaciones con bonificación extraordinaria del 9 %, vacaciones), asiento contable de planilla, parámetros RMV y tope asegurable AFP | **Muy relevante** como punto de partida, pero **incompleto** (ver §3) |
| Analítica/Dashboard | KPIs, reportes, exportación CSV | Referencia |

## 3. Brechas importantes frente a lo que NovaERP necesita
**Planilla (el módulo que más pesa):**
- No encontré **régimen MYPE** (búsqueda de "mype": 0 coincidencias); el modelo asume el **régimen general privado**. Hay que soportar general **y** MYPE.
- No encontré **renta de quinta categoría**, **horas extras, faltas/tardanzas, licencias, subsidios**, **liquidación por cese**, **utilidades**, **T-Registro**, **PLAME**, ni **boleta de pago electrónica** (0 coincidencias de esos términos).
- Los parámetros (RMV = 1025, tope AFP = 10878) están **sembrados como datos de 2024 sin vigencia histórica**; se necesita **tabla con vigencia** y verificación de los valores actuales.
- Hay **una sola planilla por mes/año** (`Anio+Mes`), sin tipos (normal, gratificación, CTS, liquidación) ni por empresa/sucursal.
- Cálculo mensual simple: sueldo + asignación familiar, AFP/ONP, EsSalud. Para 50-500 trabajadores faltan rendimiento, cierre/recálculo y control de versiones.
- El asiento de planilla es **global** (4 líneas), no por centro de costo.
- Hay pruebas (`PlanillaServiceTests`, `BeneficioSocialServiceTests`), lo cual es bueno; **no las ejecuté**.
- Un commit reciente corrige que la planilla *"pagaba a trabajadores antes de su ingreso"*: señal de que las reglas aún se están descubriendo.

**Facturación electrónica:** el simulador es una **buena base de contrato y escenarios**, pero hoy **no** produce UBL 2.1 válido, firma ni CDR real. Para NovaERP hay que (a) renombrar el contrato (`IOseGateway`), (b) generar UBL 2.1 real contra XSD, (c) firmar con un certificado de prueba y (d) validar con el catálogo real de errores, dejando el modo simulado solo para el emulador.

**Contabilidad:** plan PCGE **parcial**, libros solo **Mayor y Balance de comprobación**; **no hay PLE** (libros electrónicos) ni periodos contables cerrables verificados.

**Faltantes frente al alcance acordado:** MRP, activos fijos, CRM (oportunidades), servicio (llamadas, contratos, garantías), motor de **aprobaciones** (no vi nada), campos definidos por el usuario, **multi-tenant SaaS** (hay `EmpresaId` dentro de una base compartida; falta aislamiento y aprovisionamiento).

## 4. Hallazgos de seguridad y calidad que afectan una reutilización
- El README publica **credenciales iniciales** (`admin` / contraseña fija) y menciona que **ya hubo exposición de la clave JWT y de la contraseña de `sa` en el repositorio** (rotada la clave JWT; la contraseña de BD aún recomendada). Si va a reutilizar el historial de git, **revise que no queden secretos** en commits anteriores.
- Los datos de **planilla** son personales sensibles; la nueva plataforma debe cifrar y auditar el acceso.
- Commits frecuentes de **correcciones de UI de Blazor Server** (modal atascado, scroll bloqueado, reconexión del circuito). Es un indicio de fragilidad de la interfaz **[I]**.

## 5. Diferencias de tecnología con lo propuesto para NovaERP (doc 03)
| Aspecto | `Business` | NovaERP propuesto | Observación |
|---|---|---|---|
| Runtime | .NET 10 | .NET 9/10 | Compatible |
| BD | **SQL Server** | **PostgreSQL** | SQL Server no es libre (Express tiene límites de tamaño); choca con "uso libre" y MIT para SaaS/on-premise |
| UI | **Blazor Server + MudBlazor** | React + TypeScript | Blazor Server mantiene una conexión SignalR por usuario: complica escalado SaaS; MudBlazor es MIT. Ventaja: todo en C# |
| Arquitectura | Capas clásicas, un solo proyecto por capa | Monolito **modular** con fronteras | Business mezcla todos los módulos en las mismas capas |
| Multi-tenant | `EmpresaId` en la misma BD | Tenant aislado (BD o RLS) | Hay que reforzar |
| Licencia | No encontré archivo `LICENSE` | MIT | Definir licencia explícita antes de reusar código |

## 6. Cómo conviene usarlo (propuesta [I])
**No recomiendo copiar el proyecto tal cual**, pero sí **aprovecharlo de cuatro formas**:
1. **Como especificación ejecutable:** sus servicios y pruebas documentan reglas que ya descubrió (planilla, beneficios, asientos, simulador OSE). Se extraen como **casos de prueba** (golden tests) para NovaERP.
2. **Como fuente de código portable:** lógica pura sin dependencia de UI/ORM (cálculo de beneficios, validaciones RUC/DNI, simulador OSE, generación de asientos) se **porta** a los módulos de NovaERP, adaptándola a nuestra arquitectura, con sus pruebas.
3. **Como base de datos de ejemplo** para pruebas de rendimiento y de planilla en paralelo (sustituye la "planilla actual para comparar" que no existe).
4. **Como referencia de pantallas** (flujos de usuario ya probados).

**Decisión pendiente, importante:** ¿**evolucionar `Business`** (tomándolo como base del producto) o **construir NovaERP desde cero** y portar piezas? Evaluación [I]:

| Opción | Pros | Contras |
|---|---|---|
| A. Evolucionar `Business` | Ahorra meses: ya hay ~40 servicios, seguridad, UI, pruebas | Hereda SQL Server y Blazor Server (conflicto con SaaS/libre), capas sin módulos, deuda desconocida (no se ha auditado) |
| B. NovaERP nuevo, portando piezas | Arquitectura modular, PostgreSQL y multi-tenant correctos desde el inicio; se reutiliza lo mejor | Más trabajo inicial; hay que reescribir UI y persistencia |
| C. Híbrido | Mantener **.NET + capas de dominio/aplicación** de `Business`, **migrar a PostgreSQL** y reorganizar en módulos; UI a decidir (Blazor o React) | Requiere refactor grande, pero se ahorra en reglas de negocio |

Mi recomendación: **B o C**, según cuánta confianza tenga en la calidad del código de `Business`. Para decidir bien, el siguiente paso es **auditarlo** (compilar, ejecutar pruebas, medir cobertura, revisar los modelos de datos y las reglas contables).

## 7. Sobre sus respuestas
1. **Sin laboralista/contador:** se asume el riesgo; mitigaciones propuestas: (a) **fuentes oficiales** (SUNAT, MTPE, SBS, SUNAFIL, normas con rango de ley) citadas por cada regla en el código, (b) **tablas con vigencia y fuente**, (c) **golden tests** con los ejemplos oficiales, (d) advertencia visible en la UI "validar con su contador" hasta que haya validación profesional. **No es recomendable operar planilla real sin validación profesional**; eso queda como condición de salida a producción, no de desarrollo.
2. **Régimen general y MYPE primero:** el cálculo debe ser por **régimen** (estrategia/plug-in), no con condicionales dispersos.
3. **50-500 trabajadores por empresa:** el cálculo debe ser por lotes, auditable y reprocesable; no un `foreach` en memoria sin control de versiones.
4. **Sin planilla para comparar:** usaremos los **ejemplos oficiales** y la base de `Business`, más casos construidos con normativa citada.

## 8. Qué necesito de usted
1. **A/B/C** (o que audite primero `Business` antes de decidir).
2. ¿`Business` es de su **propiedad** y puede licenciarse bajo **MIT**? (No hay `LICENSE`; el código tiene secretos expuestos en historial, según su README.)
3. ¿Prefiere que **investigue en la web** (SUNAT, MTPE, SBS) los parámetros y reglas de planilla (MYPE, quinta categoría, CTS, gratificaciones, T-Registro, PLAME) y los documente con fuente? Es lo que haría falta ya, **antes de programar**.
