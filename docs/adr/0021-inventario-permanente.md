# ADR 0021 — Inventario permanente (PLE 12.1 y 13.1) y periodos presentados

Fecha: 2026-12-10. Estado: aceptado. Estructura en [libros-electronicos.md](../contabilidad/libros-electronicos.md), sección 7.
**Sin validar con el programa PLE ni por un contador.**

## Decisión
- 12.1 y 13.1 salen del kardex, por establecimiento anexo y artículo. El almacén guarda el código de establecimiento (0000 por defecto)
  y el artículo su tipo de existencia (tabla 5, 01 por defecto). La unidad se traduce a la tabla 6 con una equivalencia fija.
- Cada línea se sustenta con el comprobante que movió el stock; la recepción sin factura usa la guía si la referencia tiene formato
  serie-número, y si no, va como 00 con una advertencia.
- **Periodos presentados:** al generar un libro PLE (5.1, 6.1, 12.1 o 13.1) se añaden con estado 8 las líneas de periodos ya
  presentados que no figuraban en el archivo enviado. El estado 9 no se usa: asientos y kardex son de solo añadir.
- Catálogo de existencias (tabla 13): parámetro `books.stock_catalog`, 9 por defecto.

## No incluido
- Códigos UNSPSC/GTIN.
- Ajustes del SIRE sobre registros de ventas y compras ya presentados.
- Se interpretó el campo de periodo de una línea con estado 8 como el periodo del archivo: confirmarlo con el programa PLE.
