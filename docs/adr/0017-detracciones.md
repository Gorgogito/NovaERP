# ADR 0017: Detracciones (SPOT)

Fecha: 2026-12-10. Estado: aceptada, **sin homologar ni revisar por un contador**.

- Se elige el código (catálogo 54, solo servicios) al facturar, al registrar la factura del proveedor o el gasto con factura. Solo si el total supera el monto mínimo (700; parámetro `spot.threshold`). La tasa puede cambiarse con `spot.rate.{código}`.
- El importe a depositar se redondea a soles enteros **[por confirmar]**.
- XML: tipo de operación 1001, leyenda 2006, `PaymentMeans` con la cuenta del Banco de la Nación del emisor y `PaymentTerms` con código, porcentaje e importe. Las cuotas al crédito van por el neto sin la detracción. El medio de pago `001` y la estructura deben contrastarse en la homologación; el emulador solo comprueba que las piezas existan.
- No genera asiento propio: el depósito es un cobro o pago con medio «Depósito de detracción» y número de constancia. Para separar el saldo, registre una cuenta de caja y bancos «Detracciones». No hay subcuenta 1042 porque la 104 de la plantilla admite asientos.
- Sin soporte: bienes de los anexos 1 y 2, transporte de carga (valor referencial), autodetracción, moneda extranjera, constancia en el RCE y exigir el depósito para el crédito fiscal. No se avisa si una operación sujeta se emite sin código.
