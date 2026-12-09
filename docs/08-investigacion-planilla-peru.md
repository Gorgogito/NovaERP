# 08 · Investigación: reglas de planilla en Perú (borrador con fuentes)

**Fecha de la investigación:** 2026-12-08 · **Alcance:** régimen general y MYPE; quinta categoría; gratificaciones; CTS; T-Registro/PLAME; parámetros vigentes.

## 0. Advertencias
- **Esto no es asesoría laboral ni tributaria.** Hice 5 búsquedas web. La mayoría de resultados son **fuentes secundarias** (prensa, blogs de RR. HH. y consultoras), con pocos enlaces a normas oficiales. Cada regla lleva una etiqueta:
  - **[O]** respaldada por un enlace a documento oficial (SUNAT, SUNAFIL, El Peruano, MTPE) que apareció en los resultados.
  - **[S]** solo fuente secundaria (concuerdan varias, pero sin norma citada).
  - **[K]** mi conocimiento general; **no apareció en las búsquedas**; hay que verificar.
  - **[X]** las fuentes **se contradicen**.
- **No leí el texto completo de ninguna norma**; solo los resúmenes del buscador. Por tanto nada de aquí debe pasarse a código sin abrir la norma citada.
- Las cifras (RMV, UIT, tasas) **cambian**: irán a **tablas con vigencia**, no al código.

## 1. Parámetros vigentes (a diciembre de 2026)
| Parámetro | Valor hallado | Estado |
|---|---|---|
| **UIT 2026** | **S/ 5 500** (DS 301-2025-EF) | [S] varias fuentes coinciden; un sitio dice 5 350 (probable error) |
| **RMV** | **S/ 1 230 desde el 1-oct-2026**; **S/ 1 300** en el primer semestre de 2027 (DS 015-2026-TR, publicado el 28-sep-2026) | [S] El Peruano (noticias) y consultoras; **verificar el decreto** |
| RMV anterior | S/ 1 130 (desde 1-ene-2025, DS 006-2024-TR) | [S] |
| **Asignación familiar** | 10 % de la RMV (**≈ S/ 123** con RMV 1 230) | [K] regla; el monto es cálculo mío; una fuente (LinkedIn) lo estima |
| **EsSalud** | 9 % de la remuneración, **a cargo del empleador** | [X] una fuente lo presenta como aporte del trabajador; la lectura habitual es empleador. **Verificar** |
| **AFP** | Aporte obligatorio **10 %** + prima de seguro + comisión (por flujo o mixta), **varía por AFP y cambia** | [S] (ejemplo Habitat: comisión 1,47 %, prima 1,37 %) → **tomar de la SBS** |
| **ONP** | 13 % | [K] no apareció en las búsquedas |

**Hallazgo para `Business`:** su semilla tiene **RMV 1 025 y tope AFP 10 878** (datos de 2024). **Están obsoletos**, y el cálculo de asignación familiar y beneficios sale mal con ellos.

## 2. Regímenes laborales
### 2.1 General (régimen laboral de la actividad privada)
- **CTS** completa, **gratificaciones** de julio y diciembre completas, **30 días de vacaciones** [K, vacaciones].
- Derecho a CTS: trabajadores con jornada de **al menos 4 horas diarias en promedio** [S, nota de SUNAFIL].

### 2.2 MYPE (Ley MYPE y su TUO)
Condición de acceso: **estar inscrita y vigente en el REMYPE** (Ministerio de Trabajo). **Si no lo está, SUNAFIL puede exigir todos los beneficios del régimen general** (gratificaciones, CTS completa, vacaciones), con efectos retroactivos [S/O: nota de SUNAFIL en gob.pe].

| Concepto | Microempresa | Pequeña empresa | Estado |
|---|---|---|---|
| Vacaciones | **15 días** | **15 días** | [S] |
| CTS | **No corresponde** | **50 % de la CTS general** | [S]; una tabla contradice y da CTS a la micro → **[X] verificar** |
| Gratificaciones | **No corresponden** | **Media gratificación** (50 %) | [S] |
| Seguro de salud | SIS (financiado parcialmente por el Estado) | EsSalud (aporte del empleador) | [K] no confirmado en las búsquedas |
| Tope de ventas anuales | Micro hasta 150 UIT; pequeña hasta 1 700 UIT | | [K] **verificar**; hay propuestas de cambios |

Notas:
- **No confundir** el **Régimen MYPE Tributario (RMT)** con el **régimen laboral MYPE**: el tributario no determina el laboral [S].
- Si una empresa **migra al régimen general**, el trabajador **conserva lo acumulado** y desde ese momento recibe todos los beneficios [S].
- **Diseño:** el régimen debe ser un **atributo por trabajador y vigencia** (con fecha de inicio), no solo por empresa.
- **Pendiente [P]:** un artículo de Infobae (2026-07-02) sugiere que "los trabajadores MYPE también reciben gratificación" **bajo ciertas condiciones**: leerlo y el TUO antes de modelar.

## 3. Gratificaciones (régimen general)
| Regla | Estado |
|---|---|
| Se pagan en **julio** (semestre ene-jun) y **diciembre** (semestre jul-dic); plazo: **hasta el 15 de julio / 15 de diciembre** | [S] |
| Importe = **remuneración mensual** ÷ 6 × **meses completos** del semestre | [S] |
| **Bonificación extraordinaria: 9 %** del monto (si el trabajador está en EsSalud) o **6,75 %** (si tiene EPS), Ley 30334 | [S] |
| La gratificación **no tiene descuentos** (no AFP/ONP) y la bonificación solo afecta a **renta de quinta** | [S] |
| **Remuneración computable:** el reglamento la fija al **30 de junio / 30 de noviembre**; un informe del MTPE (Nº 385-2011-MTPE/4/8) la ve como la **percibida** en esa fecha | **[X] verificar** |
| Conceptos variables (comisiones, horas extras): se promedian si son regulares | [K] no confirmado |

## 4. CTS (régimen general)
La búsqueda **no devolvió resultados sobre CTS**. Lo siguiente es **[K] y debe verificarse** antes de usarse:
- Depósito **semestral**: **15 de mayo** (periodo nov-abr) y **15 de noviembre** (periodo may-oct), en la entidad elegida por el trabajador.
- Importe: **1/12** de la remuneración computable por mes completo, más **1/6 de la última gratificación** por mes, dividido en 12; días en proporción 1/30.
- Remuneración computable: sueldo básico, asignación familiar, promedio de variables regulares y 1/6 de la gratificación.
- **Intangible**; retiros limitados (disponibilidad de parte de lo depositado según ley vigente: **[P] verificar**).
- La **constancia de depósito** al trabajador y el **cese** generan liquidación de CTS trunca.

## 5. Renta de quinta categoría
| Regla | Estado |
|---|---|
| Se calcula **proyectando** la remuneración anual: sueldos, gratificaciones y bonificaciones del año | [S] |
| **Deducción de 7 UIT** (S/ 38 500 con UIT 5 500) en la retención mensual; los gastos deducibles adicionales (hasta 3 UIT) se aplican al final del año | [S] |
| **Escala acumulativa:** 8 % hasta 5 UIT · 14 % de 5 a 20 · 17 % de 20 a 35 · 20 % de 35 a 45 · 30 % más de 45 UIT | [S] (marginal por tramos) |
| **Retención mensual:** impuesto anual proyectado dividido entre 12 al inicio; luego se ajusta | [S] simplificado |
| **Divisores por mes** del procedimiento reglamentario: ene-mar ÷12 · abr ÷9 · may-jul ÷8 · ago ÷5 · set-nov ÷4 · dic = saldo | **[K] no confirmado en esta búsqueda**: verificar en el Reglamento (art. 40) |
| Ejemplo de la fuente: renta neta S/ 73 500 → impuesto anual S/ 8 640 → retención mensual S/ 720 | [S] |
| Ingresos de **otros empleadores** en el año, **retenciones previas**, trabajador que **ingresa a mitad de año** | [K] verificar |
| **Certificado de retenciones** y declaración anual | [K] verificar |

Fuentes oficiales que aparecieron y **hay que leer**: Resolución de Superintendencia **000390-2025/SUNAT** y **000059-2026/SUNAT**, e Informe/Oficio de SUNAT 000125-2025 (ver Fuentes).

## 6. T-Registro y PLAME
| Dato | Estado |
|---|---|
| La **Planilla Electrónica** tiene dos componentes: **T-Registro** (registro base del trabajador) y **PLAME** (declaración mensual) | [S/O] |
| **PDT PLAME, Formulario Virtual 0601**: **versión 4.6** (RS 000016-2026/SUNAT, desde el periodo de enero 2026) y **versión 4.7** (RS **000213-2026/SUNAT**, disponible **desde el 30-oct-2026**, para periodos nov-2011 a sep-2026) | [O] resoluciones de SUNAT |
| El T-Registro puede exportarse como archivo personalizado **.ENC** e importarse en el PDT PLAME | [S] |
| **Estructura de archivos de importación:** Anexo 3 de la **RM 121-2011-TR** y sus modificatorias | [O] referenciada; **no leída**; **[P]** |
| **Boleta de pago electrónica**: **no encontré el formato oficial** | **[P]** |
| Periodicidad y vencimientos según cronograma de SUNAT por último dígito del RUC | [K] |

**Implicación de diseño:** NovaERP no reemplaza al PDT PLAME: debe **generar los archivos de importación** (T-Registro y PLAME) y los reportes de apoyo; el contribuyente los presenta en SUNAT. Mientras no leamos el Anexo 3, **no se implementa la exportación**.

## 7. Otros conceptos (no investigados aún) [P]
Vacaciones (devengo, goce, truncas), **utilidades**, horas extras (sobretasas), descuentos judiciales, **subsidios** (maternidad/incapacidad), SCTR, seguro de vida ley, **liquidación de beneficios sociales**, **descanso médico**, tardanzas y faltas, y el **tratamiento del mes de ingreso/cese**.

## 8. Qué significa para el diseño de NovaERP [I]
1. **Parámetros con vigencia y fuente** (UIT, RMV, tasas AFP, tramos de renta, % de bonificación), cargados desde datos y auditados.
2. **Régimen por trabajador con vigencia** (general / micro / pequeña) y **reglas por régimen** como estrategias independientes.
3. **Tipos de planilla** distintos: mensual, gratificación, CTS, vacaciones, liquidación, utilidades.
4. **Motor de quinta categoría** con proyección, retenciones previas y otros empleadores.
5. **Golden tests** a partir de **ejemplos oficiales**; cada prueba cita la norma.
6. **Condición de salida a producción:** revisión por un profesional (contador/laboralista) de los casos de prueba y resultados. Mientras tanto, la UI debe indicar "cálculo no validado profesionalmente".
7. **Rendimiento:** 50-500 trabajadores por empresa: cálculo por lotes, reprocesable, con versiones del resultado.

## 9. Pendientes de investigación (próximas sesiones)
1. Leer: **TUO de la Ley MYPE** y su reglamento; **Reglamento de la Ley del Impuesto a la Renta, art. 40**; **Ley de CTS (TUO D.S. 001-97-TR)**; **Ley 27735 y 30334** (gratificaciones); **RM 121-2011-TR**; resoluciones de SUNAT de PLAME 4.7.
2. Confirmar **ONP**, **EsSalud**, **SIS**, **SCTR**, y límites para MYPE.
3. **Tasas AFP vigentes** en el sitio de la SBS/AFP.
4. **Vacaciones, horas extras, utilidades, liquidación.**
5. **Boleta de pago electrónica**: formato y obligación.

## Fuentes (todas consultadas solo mediante resultados de búsqueda; no se abrió su texto completo)
**Oficiales / institucionales**
- [SUNAFIL: pequeñas empresas no inscritas en el REMYPE deben pagar CTS completa](https://www.gob.pe/institucion/sunafil/noticias/1389500-pequenas-empresas-que-no-esten-inscritas-en-el-remype-tienen-que-pagar-cts-completa)
- [SUNAT RS 000213-2026 (PDT PLAME 4.7)](https://www.sunat.gob.pe/legislacion/superin/2026/000213-2026.pdf)
- [SUNAT RS 000016-2026 (PDT PLAME 4.6)](https://www.sunat.gob.pe/legislacion/superin/2026/000016-2026.pdf)
- [SUNAT RS 000059-2026](https://www.sunat.gob.pe/legislacion/superin/2026/000059-2026.pdf)
- [SUNAT RS 000390-2025](https://www.sunat.gob.pe/legislacion/superin/2025/000390-2025.pdf)
- [SUNAT Oficio/Informe 000125-2025](https://www.sunat.gob.pe/legislacion/oficios/2025/informe-oficios/i000125-2025-7T0000.pdf)
- [SUNAT Orientación: PDT PLAME](https://orientacion.sunat.gob.pe/pdt-plame)
- [SUNAT Orientación: T-Registro y PLAME (PDF)](https://orientacion.sunat.gob.pe/sites/default/files/inline-files/PDF%20de%20T-Registro%20y%20PLAME.pdf)
- [El Peruano: aprueban nueva versión del PDT PLAME 0601](https://busquedas.elperuano.pe/api/visor_html/2482543-1)

**Prensa y consultoras (secundarias)**
- [El Peruano: nueva RMV S/ 1 230](https://elperuano.pe/noticia/305879-desde-hoy-rige-la-nueva-rmv-sueldo-minimo-sube-a-s-1230-y-cambia-otros-conceptos-laborales)
- [El Peruano: RMV a S/ 1 300 en dos tramos](https://elperuano.pe/noticia/305663-gobierno-oficializa-incremento-de-la-remuneracion-minima-vital-a-s-1300-en-dos-tramos)
- [El Peruano: gratificación y bonificación](https://elperuano.pe/noticia/309806-cuanto-recibiras-de-gratificacion-conoce-como-calcular-el-beneficio-y-la-bonificacion-adicional-de-diciembre)
- [El Peruano: gratificación de Fiestas Patrias + 9 %](https://elperuano.pe/noticia/246748-gratificacion-por-fiestas-patrias-sera-un-sueldo-integro-mas-9-adicional)
- [Infobae: trabajadores MYPE y gratificación (2026-07-02)](https://www.infobae.com/peru/2026/07/02/los-trabajadores-mype-tambien-reciben-gratificacion-estas-son-las-condiciones/)
- [Perú Gestiona: renta de quinta categoría 2026](https://perugestiona.pe/tramites-sunat/impuesto-renta-quinta-categoria/)
- [Perú Gestiona: cálculo de quinta 2026](https://perugestiona.pe/tramites-sunat/renta-quinta-categoria-calculo/)
- [Perú Gestiona: régimen laboral MYPE](https://perugestiona.pe/derechos-laborales/regimen-laboral-mype/)
- [Talana: régimen laboral MYPE](https://web.talana.com/es-pe/blog/regimen-laboral-mype-en-peru-beneficios-y-obligaciones)
- [Buk: T-Registro y PLAME](https://www.buk.pe/blog/t-registro-plame)
- [Perú Gestiona: planilla electrónica PLAME 2026](https://perugestiona.pe/tramites-sunat/planilla-electronica-plame/)
