# ADR 0002 · Monolito modular

- **Estado:** aceptada · **Fecha:** 2026-12-09

**Contexto.** Un ERP confirma en una sola transacción un documento, su asiento contable y el movimiento de inventario. Distribuir esa unidad de consistencia desde el inicio añade complejidad sin beneficio. El equipo es de una persona más asistente de IA.

**Decisión.** Un solo despliegue (host `NovaERP.Api`) con **módulos** aislados:
- Cada módulo tiene un proyecto de implementación (`NovaERP.Modules.X`) y uno de **contratos** públicos (`NovaERP.Modules.X.Contracts`).
- Un módulo **solo** puede referenciar los `Contracts` de otro, nunca su implementación.
- Los `Contracts` solo dependen de `BuildingBlocks`; `BuildingBlocks` no depende de módulos ni del host; los módulos no dependen del host.
- Cada módulo registra servicios y endpoints mediante `IModule`, listado **explícitamente** en `Program.cs` (sin reflexión).
- Cada módulo usará su propio **esquema** de PostgreSQL; no habrá claves foráneas entre esquemas de módulos distintos (se referencian por identificador).
- Las reglas se verifican con `tests/NovaERP.ArchitectureTests` y rompen el build si se violan.

**Consecuencias.** Transacciones ACID simples entre módulos mediante eventos en proceso (outbox para integraciones). Se puede extraer un módulo a servicio más adelante porque su frontera ya está definida.

**Limitación conocida.** Con un solo módulo (Platform), las pruebas de frontera entre módulos aún no ejercitan casos reales; se volverán significativas al agregar el segundo módulo.

**Descartadas.** Microservicios desde el día 1; monolito en capas por tecnología (degenera en acoplamiento).
