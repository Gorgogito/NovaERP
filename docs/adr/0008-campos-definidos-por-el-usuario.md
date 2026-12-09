# ADR 0008 · Campos definidos por el usuario (UDF): `jsonb` con índices de expresión

- **Estado:** aceptada · **Fecha:** 2026-12-09

**Contexto.** Todo ERP necesita campos extra por cliente (en SAP Business One: UDF/UDT/UDO). Hay que decidir cómo guardar sus valores sin recompilar ni alterar tablas por cliente.

**Experimento** (PostgreSQL 17.6 local, **datos sintéticos**: 500 000 filas, 3 campos —texto con ~200 valores, número y fecha—, una sola máquina, una sola corrida; sirve para el orden de magnitud, no como benchmark definitivo):

| | Columnas reales | `jsonb` |
|---|---|---|
| Tamaño de tabla (sin índices) | 29 MB | 53 MB (≈ 1,8×) |
| Tamaño con 1 índice | 32 MB | 63 MB |
| Filtro por texto, sin índice | 42 ms | 65 ms |
| Igualdad por texto, con índice por campo | 2,9 ms | **1,9 ms** (índice de expresión) |
| Igualdad por texto, con índice GIN genérico | n/a | 21,6 ms |
| Rango numérico, con índice por campo | 0,40 ms | 0,75 ms (índice de expresión con *cast*) |

**Decisión.**
- Cada tabla de negocio que admita campos de usuario tendrá una columna `udf jsonb not null default '{}'`.
- Los **metadatos** viven en `platform.udf_definitions` (entidad, clave, etiqueta, tipo, obligatorio, opciones, buscable, activo). La **clave y el tipo no cambian nunca**: los datos ya guardados dependen de ellos. Desactivar un campo no borra sus datos.
- Tipos: `text`, `number`, `date`, `boolean`, `list`. Los valores se validan y normalizan en la aplicación (`IUdfValidator`), una sola vez para todos los módulos; los números se guardan como número y las fechas como `AAAA-MM-DD`.
- Los campos marcados **buscables** recibirán un **índice de expresión propio** sobre la columna `udf` de la tabla que corresponda (no un GIN genérico, que fue ~10× más lento en igualdad). La creación del índice la hará el módulo dueño de la entidad cuando exista; hoy solo se guarda la marca.

**Consecuencias.** Casi 2× de espacio y un poco más de lentitud en barridos completos frente a columnas reales, pero con índices por campo el rendimiento de las búsquedas es equivalente. A cambio no hay DDL por cliente.

**Pendiente.** Registro de entidades (qué tabla/columna corresponde a cada nombre de entidad) y creación automática de índices; tablas de usuario (UDT) y objetos de usuario (UDO) completos quedan para después.
