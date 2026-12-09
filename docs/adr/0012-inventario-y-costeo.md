# ADR 0012 · Inventario y costeo

- **Estado:** aceptada con una salvedad contable (ver abajo) · **Fecha:** 2026-12-09

**Decisiones.**
- **Costeo por promedio ponderado móvil**, detrás de la interfaz `ICostingStrategy` (hoy es la única implementación; PEPS u otro método se agregaría como otra estrategia). Elegido por ser el más habitual y el que usaba Business; **no se consultó a un contador** y la estrategia no es aún un parámetro por cliente.
- **Kardex inmutable** (`inventory.ledger`): una fila por efecto sobre (artículo, almacén) con el saldo resultante; sin UPDATE/DELETE/TRUNCATE (triggers). Los saldos vigentes viven en `inventory.balances`, con restricciones `quantity >= 0` y `value >= 0`.
- **Concurrencia:** cada movimiento bloquea las filas de saldo afectadas con `FOR UPDATE` en un orden fijo (sin interbloqueos); 20 salidas simultáneas sobre 10 unidades dejan exactamente 10 exitosas y stock cero (probado).
- **Valoración:** las salidas se valoran al promedio vigente; al vaciar el stock se retira todo el valor (sin centavos residuales). Los traslados ingresan al destino exactamente el valor que salió del origen. Cantidades con 4 decimales, costo unitario con 6, valores con 2.
- **Stock negativo no permitido.**
- **Cronología:** no se admite registrar un movimiento con fecha anterior al último movimiento del artículo en ese almacén (ni fechas futuras), para que el kardex por fecha sea consistente. Es más estricto que muchos ERP; se podría relajar con recálculo de costos, que hoy no existe.
- **Correcciones:** reversa que deshace exactamente cantidad y valor del original; una sola vez, no se revierte una reversa, y falla si el stock actual ya no alcanza.
- **Puerto `IInventoryPosting`:** ventas, compras y producción moverán stock dentro de la transacción de su documento y recibirán el costo de cada línea (costo de ventas).

**Salvedad contable (no resuelta).** Los movimientos **todavía no generan asientos contables**; se hará en las rebanadas de ventas/compras, que conocen la cuenta de cada operación. Mientras tanto contabilidad e inventario no se concilian automáticamente. Tampoco hay valorización de inventarios en formato SUNAT (Registro de Inventario Permanente Valorizado / PLE) ni lotes, series o vencimientos.
