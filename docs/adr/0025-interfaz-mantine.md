# ADR 0025: Interfaz con Mantine y TanStack Table

## Estado
Aceptado (diciembre de 2026). Migrados: menú, inicio, acceso, Ventas, Compras, Finanzas (cobranzas, pagos, caja y bancos, saldos iniciales), Inventario, Maestros, Contabilidad y Configuración.

## Decisión
- **Mantine** para componentes, formularios, fechas, avisos, ventanas y buscador (Ctrl K); **TanStack Table** para las tablas;
  **React Router** para que cada pantalla y documento tenga su dirección; iconos de Tabler. Todo con licencia MIT.
- Menú lateral por áreas (`web/src/layout/nav.tsx`), tema claro u oscuro y diseño adaptable a celular.
- Las piezas comunes viven en `web/src/ui/`: `DataTable` (buscar, ordenar, paginar), `PageHeader`, `useFetch`, `useList` y `useAction`.
- Las listas de documentos (pedidos, órdenes, facturas, gastos, cobros, pagos y movimientos) buscan, ordenan y paginan en el servidor
  con `useList`. La API recibe `q`, `sort`, `dir`, `page` y `take`, responde un arreglo y pone el total en la cabecera `X-Total-Count`
  (`ListPage` en BuildingBlocks).
- Las pantallas aún no migradas se muestran dentro del menú nuevo con la clase `legacy` (estilos mínimos en `styles.css`).

## Cómo migrar una pantalla
Lista con `DataTable`; documento en su propia ruta; acciones con `useAction` (el resultado se avisa); errores de campo junto al campo;
confirmación con `modals` antes de algo que no se puede deshacer. Al terminar, quitar su `element` de `nav.tsx` y añadir las rutas en `App.tsx`.

## Límites
- Las demás tablas (documentos con saldo, antigüedad, saldos iniciales, stock, movimientos de una cuenta de caja) buscan y paginan
  sobre lo que entrega la API.
- La búsqueda en el servidor no ignora tildes y mira número, tercero, su documento, fecha (dd/mm/aaaa) e importe, no el nombre del tipo ni del estado.
- El paquete web ronda 950 kB (275 kB comprimido); si crece, cargar las pantallas bajo demanda.
- En celular, las líneas del documento se desplazan en horizontal.
- Las fechas escritas a mano dependen de `dayjs.extend(customParseFormat)` en `main.tsx`; sin él se leen como mes/día.

Los desplegables de artículos y socios usan `ui/RecordSelect`: buscan en el servidor mientras se escribe (30 resultados por consulta), para no depender del tope de 200 registros de las listas.
