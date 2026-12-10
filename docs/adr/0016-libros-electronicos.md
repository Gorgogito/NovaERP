# 0016. Libros electrónicos

Fecha: 2026-12-10. Estado: aceptado. Criterios y fuentes en [libros-electronicos.md](../contabilidad/libros-electronicos.md). **Sin validar por un contador ni con los programas de SUNAT.**

## Decisión

- Un módulo `Books` da formato a los archivos. No lee esquemas ajenos: pide los datos a Contabilidad, Ventas, Compras y Facturación electrónica por sus contratos.
- Archivos: PLE **5.1** Diario, **5.3** plan contable y **6.1** Mayor; para ventas y compras, el archivo de reemplazo de la propuesta del **SIRE** (RVIE y RCE), porque los registros 8.1 y 14.1 del PLE ya no se usan en periodos corrientes.
- Cada archivo generado se guarda con su huella. Al anotar la constancia queda fijo y no se vuelve a generar ese libro y periodo.
- RVIE: no se anotan los rechazados; las bajas van en cero. No se genera si hay comprobantes sin respuesta o rechazados sin revertir. En los libros contables esos casos solo advierten.
- Texto en Windows-1252 con CRLF (la estructura oficial no lo fija).

## Fuera de alcance

- PLE 12.1 y 13.1 (inventario permanente): solo obligan sobre 500 y 1,500 UIT y requieren tipo de existencia, unidad SUNAT y código de establecimiento, que hoy no se capturan.
- Correcciones (estados 8 y 9 del PLE y ajustes del SIRE), archivo de no domiciliados, moneda extranjera, ICBPER, ISC, destino del crédito fiscal distinto de gravado, compresión zip y envío a SUNAT.
- En el RCE no van boletas ni tickets (se advierte cuántos quedan fuera) ni recibos por honorarios.
