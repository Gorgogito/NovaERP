# ADR 0009 · Motor de aprobaciones (diseño; implementación en el hito de Ventas)

- **Estado:** aceptada e implementada (5a) · **Fecha:** 2026-12-09

**Fuentes y su límite.** Del Web Client de SAP Business One se confirmó el *flujo* (el documento que dispara una autorización se guarda como borrador; el autor espera; los autorizadores aprueban o rechazan; el autor es notificado y confirma el documento; se puede cancelar o restaurar el proceso). **No** se confirmó cómo se definen las plantillas (condiciones, etapas), que están en el cliente de escritorio. El modelo de plantillas siguiente es **diseño propio**.

**Diseño propuesto.**
- *Plantilla de aprobación*: tipo de documento, usuarios originadores (o roles), activa, y una lista ordenada de **etapas**; cada etapa tiene aprobadores (usuarios o roles) y cuántas aprobaciones se requieren.
- *Condiciones*: expresiones simples sobre campos del documento (importe total, descuento, margen, límite de crédito excedido…). Si ninguna plantilla aplica, el documento se confirma directamente.
- *Instancia*: se crea al disparar; guarda un **instantáneo del documento** (borrador), estado (`pendiente`, `aprobada`, `rechazada`, `cancelada`), decisiones con usuario, fecha y comentario.
- *Reglas*: el autor no puede aprobar su propio documento; cada aprobador decide una vez por etapa; editar el borrador reinicia el proceso; toda decisión se audita.
- *Integración*: un puerto `IApprovalGate` en `Contracts`; cada módulo de documentos lo llama antes de confirmar. Así el motor no conoce los módulos y los módulos no conocen las plantillas.

**Pendiente.** Notificaciones (correo/en la aplicación), delegación, vencimiento de solicitudes, definición de condiciones desde la interfaz.

## Implementación (rebanada 5a)

Se implementó el diseño con estas precisiones:
- **Condiciones** (de diseño propio): monto mínimo (inclusivo), monto máximo (exclusivo) y descuento mínimo; deben cumplirse todas las definidas. Una plantilla sin condiciones se rechaza (aprobaría todo).
- **Varias plantillas aplicables:** todas aplican; sus etapas se concatenan en orden de creación y se evalúan en secuencia.
- **Etapas:** aprobadores `user:<id>` o `role:<código>`, con N aprobaciones requeridas; cada aprobador decide una vez por etapa; solo la etapa actual admite decisiones; rechazar exige comentario y cierra la solicitud.
- **El autor no puede aprobar su propia solicitud.** Las etapas se congelan al crear la solicitud (editar la plantilla no altera las que están en curso).
- **Modelo de integración "por consulta":** el documento llama a `IApprovalGate.EvaluateAsync` al confirmarse. `NotRequired`/`Approved` → puede confirmarse; `Pending` → espera. Si el documento cambia (hash de hechos distinto) tras aprobarse, se exige una aprobación nueva; un rechazo o cancelación permite reintentar con una solicitud nueva. `CancelPendingAsync` cancela la pendiente al editar o anular el documento.
- **Concurrencia:** una sola solicitud pendiente por documento (índice único parcial + `ON CONFLICT DO NOTHING`); la decisión bloquea la solicitud con `FOR UPDATE`.
- **Directorio de usuarios** (`IUserDirectory`) y **parámetros** (`IParameters`) se agregaron a `Platform.Contracts`.

**Pendiente (no implementado):** notificaciones, delegación, vencimiento de solicitudes, condiciones sobre otros campos (margen, límite de crédito), pantalla de plantillas.
