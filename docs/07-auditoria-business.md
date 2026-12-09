# 07 · Auditoría técnica de `D:\ProjectsIA\Business`

**Fecha:** 2026-12-08 · Complementa el doc 06. La auditoría se hizo sobre una **copia en la carpeta temporal** (sin `.git`, `bin`, `obj`); **`Business` no fue modificado**. No se levantó la aplicación ni se conectó a ninguna base de datos.

## 1. Resultados medidos
| Verificación | Resultado |
|---|---|
| Compilación (`dotnet build`, SDK 10.0.401) | **Correcta, 0 errores, 42 advertencias** (13 s) |
| Pruebas (`dotnet test`) | **91 de 91 superadas**, 0 fallos |
| Tamaño | ~16 100 líneas de C# de producción (sin migraciones), ~1 640 líneas de pruebas, 46 páginas Razor |
| Pruebas por servicio | Existen para Asiento, Beneficio social, Categoría, Cliente, Correlativo, Facturación electrónica, Inventario, OSE simulado, Planilla. **No hay** para Factura, Pedido, Cotización, Compras, Recepción, Producción, Cobros/Pagos, Libros, Estados financieros, Seguridad |
| Commits | 19 |

Las pruebas pasando indican que lo cubierto funciona **según lo que esas pruebas afirman**; no prueba que las reglas sean correctas desde el punto de vista contable o legal.

## 2. Hallazgos

### 2.1 Dependencias y licencias (impacta MIT y seguridad)
- **AutoMapper 16.1.1** con **dos vulnerabilidades de gravedad alta** reportadas por NuGet (GHSA-6vhm-j9h7-f9gh, GHSA-gpwp-5797-mjff). Además, desde su versión 15 AutoMapper pasó a un **modelo de licencia comercial** **[K, no verificado en esta sesión]**, lo que **no es compatible con un producto MIT de uso libre**. Hay desajuste con `AutoMapper.Extensions.Microsoft.DependencyInjection 12.0.1`.
- **`System.Security.Cryptography.Pkcs 9.0.4`**: una vulnerabilidad alta y otra moderada.
- **SQL Server** como único motor (licencia comercial; la edición gratuita tiene límites).
- No hay archivo `LICENSE`.

### 2.2 Seguridad
- `appsettings.json` ya no contiene secretos (usa user-secrets), lo cual es correcto.
- En el **historial de git** hay al menos **1 commit** que introdujo texto `Password=` y **2** que tocan `Secret": "` en JSON. El README reconoce una exposición previa. **No revisé ni imprimí los valores.** Antes de publicar el repositorio bajo MIT hay que **limpiar el historial** (o publicar un historial nuevo) y **rotar** la contraseña de la base de datos.
- El README publica las credenciales del usuario inicial `admin`.

### 2.3 Arquitectura y datos
- **Multi-tenant por filtro de consulta** (`HasQueryFilter` con `EmpresaId` e `IsActive`) en 33 entidades: sirve para varias empresas en una BD, pero **no aísla** por tenant ni resuelve el aprovisionamiento SaaS.
- **87 columnas decimales con precisión definida**: bien.
- **Asientos automáticos** desde Factura, Cuentas por cobrar/pagar, Recepción de compra, Orden de fabricación, Planilla y Beneficios. Faltan los de otros documentos (p. ej., notas de venta, entregas, cobros/pagos en detalle: **no verificado**).
- **Plan PCGE sembrado con ~29 cuentas**: es un subconjunto; un plan peruano real tiene cientos.
- **Sin periodos contables ni cierre** (0 coincidencias para periodo contable/cierre).
- **Costeo de inventario:** hay `CostoPromedio` en el stock; no vi FIFO ni valoración por capas.
- **Capas por tecnología**, no por módulo: todos los módulos comparten los mismos proyectos Domain/Application/Persistence.
- **UI Blazor Server:** los commits recientes corrigen modales atascados, scroll y reconexión del circuito.

### 2.4 Contenido funcional frente al alcance de NovaERP
| Módulo requerido | Estado en `Business` |
|---|---|
| Seguridad/roles/auditoría | Presente |
| Maestros, inventario, ventas, compras | Presentes, de profundidad media (según nombres y tamaño de servicios; no revisé reglas una a una) |
| Facturación electrónica (OSE) | Simulador completo de flujo, **sin UBL real ni firma** |
| Cobros/pagos/banca | CxC/CxP y cobros/pagos; **no vi conciliación bancaria** |
| Contabilidad PCGE | Parcial (ver arriba) |
| PLE | **No** |
| Aprobaciones | **No** |
| CRM | **No** (clientes y cotizaciones, sin oportunidades/actividades) |
| Servicio | **No** |
| Producción | Recetas y órdenes; **no MRP** |
| Activos fijos | **No** |
| RR. HH. y planilla | Parcial: trabajador, planilla mensual (régimen general), AFP/ONP/EsSalud, CTS, gratificación, vacaciones. **Sin MYPE, quinta categoría, horas extras, faltas, liquidación, utilidades, T-Registro/PLAME** |
| Campos definidos por el usuario | **No** |
| Parámetros con vigencia | **No** (RMV 1 025 y tope AFP 10 878 fijos, datos de 2024) |

## 3. Valoración
**Fortalezas:** compila, 91 pruebas verdes, estructura limpia con DI y FluentValidation, multiempresa y auditoría, simulador OSE con escenarios útiles, precisión decimal definida, buenos comentarios en el código que citan la norma (p. ej., Ley 30334).

**Debilidades para el objetivo de NovaERP:**
1. **Motor y UI** no alineados con "uso libre" y SaaS (SQL Server, Blazor Server).
2. **AutoMapper** con vulnerabilidades y probable licencia incompatible con MIT.
3. **Cobertura de pruebas baja** (solo 9 de ~40 servicios).
4. **Contabilidad incompleta** (periodos, libros, plan).
5. **Planilla** limitada al caso simple.
6. **Historial de git con secretos.**

## 4. Recomendación (para su decisión)
Con los datos medidos, me inclino por la **Opción C (híbrido)**, **con matices**:
- **Conservar y portar** el dominio y la lógica de aplicación que **ya está probada** (planilla, beneficios, asientos, simulador OSE, validaciones RUC/DNI, correlativos), junto con sus pruebas, a la estructura modular de NovaERP.
- **No arrastrar** AutoMapper (mapeo manual o generado en compilación con un generador de licencia permisiva), ni SQL Server (migrar a **PostgreSQL**), ni el historial de git.
- **UI:** decidir entre **Blazor** (si prefiere C# en todo) y **React**. Dado el volumen de correcciones de Blazor Server y el objetivo SaaS, **recomiendo React + TypeScript**, o a lo sumo **Blazor WebAssembly/Interactive Auto** si insiste en C#. **Sin decidir; es suya.**
- **Repositorio nuevo, historial limpio**, licencia MIT, y `Business` queda como referencia privada.

Con esto se ahorran las reglas ya descubiertas sin heredar las decisiones que chocan con el producto.

## 5. Qué no se auditó (límites)
- No se ejecutó la API ni la UI; no hay datos reales.
- No se revisó línea por línea la corrección contable de cada asiento ni el cálculo de cada documento de venta/compra.
- No se midió la cobertura de pruebas con herramienta (solo se contó por servicio).
- No se hizo un análisis de rendimiento.
