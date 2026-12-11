# ADR 0024: Importaciones con DAM

## Estado
Aceptado (diciembre de 2026).

## Decisión
Un solo documento sobre una orden en moneda extranjera a un proveedor del exterior (sin RUC) nacionaliza la mercadería:
- crea la **recepción** al costo puesto en almacén (FOB + flete y seguro + aranceles, en soles al tipo venta de la fecha de la DAM, repartido por valor);
- registra la **factura del exterior** (tipo 91) por FOB + flete y seguro, en su moneda;
- deja por pagar, a quien se indique (agente de aduana o SUNAT), aranceles + IGV + percepción, para cancelarlos por tesorería como cualquier deuda;
- asienta 601 y 609 contra 4212, IGV en la cuenta de crédito fiscal y percepción en 40113, y 20 contra 611.

La DAM va al registro de compras como documento 50 (aduana como serie, año y número) y al kardex valorizado con tipo de operación 18.
La recepción y la factura que crea solo se anulan anulando la importación.

## Límites
- No usa la cuenta 281 (mercadería en tránsito): se registra al nacionalizar, no al transferirse el control.
- Flete o seguro facturados por terceros se registran aparte como gasto con flete (suman al costo de la recepción).
- La factura del exterior no se informa en el registro de no domiciliados (PLE 8.2 / SIRE), ni se calcula retención por servicios de no domiciliados.
- Sin anticipos del proveedor del exterior ni arancel por partida: el arancel se reparte por valor.
- IGV, percepción y aranceles se digitan como figuran en la DAM; no se calculan.
- Criterio **[JP]** pendiente de confirmar por el contador.
