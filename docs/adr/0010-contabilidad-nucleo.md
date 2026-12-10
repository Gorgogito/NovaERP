# ADR 0010 · Contabilidad: núcleo de partida doble

- **Estado:** aceptada (sujeta a validación por un contador) · **Fecha:** 2026-12-09

**Decisiones.**
- Los asientos son **inmutables**: sin UPDATE/DELETE/TRUNCATE (triggers). Se corrigen con un **contra-asiento** (`reverses_id`, único; un contra-asiento no se revierte).
- **Partida doble garantizada en dos niveles:** validación en la aplicación (`JournalValidator`) y un *constraint trigger* diferido en la base que revisa al confirmar que debe = haber y que hay ≥ 2 líneas. Cada línea afecta un solo lado; importes con máximo 2 decimales (se rechaza, no se redondea).
- **Periodos** (año-mes): se crean abiertos al primer uso; cerrar/reabrir exige permiso propio y queda auditado. Registrar bloquea el periodo con `FOR SHARE` para que no se cierre a mitad de una operación; un trigger lo respalda.
- **Plan de cuentas:** cuentas de detalle (`is_posting`) admiten asientos; las agrupadoras no. Una cuenta de detalle no puede tener subcuentas.
- **Numeración:** serie interna `accounting.journal` / `AS` (se crea sola), consumida en la misma transacción (sin huecos). Reportes: mayor (incluye subcuentas por prefijo, saldo según naturaleza) y balance de comprobación.
- **Puerto `IJournalPosting`** en `Contracts`: ventas, compras, planilla, etc. generarán asientos con la conexión y transacción de su documento.
- **Infraestructura entre módulos:** cada módulo aporta sus migraciones por cliente (`TenantMigrationSet`) y sus permisos (`ModulePermissions`); Platform las aplica al aprovisionar y al arrancar (actualiza clientes existentes).

**Límites conocidos (no validado contablemente).**
- La **plantilla PCGE** (`Templates/pcge-inicial.csv`) es **reducida y de memoria**: no es el PCGE oficial completo y puede tener errores de nombre o naturaleza. Se carga solo por acción explícita y auditada. **Debe revisarla un contador** (y reemplazarla por el plan completo vigente) antes de uso real.
- Todos los importes están en moneda local; la moneda original por línea es solo informativa. No hay aún conversión automática, diferencia de cambio, asientos de apertura/cierre/ajuste, centros de costo ni formato PLE (CUO/correlativo mensual del Libro Diario) — el correlativo actual es una secuencia global.
- Los estados financieros (resultados por naturaleza y situación por elementos 1-5, con el resultado del ejercicio aparte) son **formatos de trabajo**, no los oficiales SUNAT/SMV, y no incluyen cierre de ejercicio ni clasificación corriente/no corriente.

## Tercero y comprobante por línea (2026-12-10)

El Libro Diario y el Mayor electrónicos piden, por línea, el documento de identidad del tercero y el comprobante (tipo, serie, número, fechas). `JournalLineDraft.Document` (o el del asiento, que se aplica a todas sus líneas) los guarda; los contra-asientos los copian. Tesorería registra una línea por documento cancelado, sin agrupar. `journal_entries.kind` distingue apertura, movimiento y cierre. Los asientos anteriores quedan sin estos datos (son de solo añadir).

Correcciones del mismo día (docs/contabilidad/criterios-contables.md): los servicios van a la 703 (la 704 es subproductos); el contra-asiento de una baja lleva la fecha del comprobante si el periodo está abierto; desde 2027 el plazo de baja se cuenta desde la generación.

## Asientos de destino (2026-12-10)

Reparto por prefijo de cuenta de gasto (62 a 68) entre cuentas de la clase 9, con abono a la 79. Se generan por mes, una vez (para rehacerlos se revierte el asiento). Se ven en Periodos. La 79 no cuenta como ingreso en los reportes. La plantilla agrega 94, 95 y 97; una empresa existente debe volver a cargarla. Que la empresa esté obligada a usar la clase 9 lo confirma su contador.
