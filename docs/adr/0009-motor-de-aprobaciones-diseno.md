# ADR 0009 · Motor de aprobaciones (diseño; implementación en el hito de Ventas)

- **Estado:** propuesta · **Fecha:** 2026-12-09

**Fuentes y su límite.** Del Web Client de SAP Business One se confirmó el *flujo* (el documento que dispara una autorización se guarda como borrador; el autor espera; los autorizadores aprueban o rechazan; el autor es notificado y confirma el documento; se puede cancelar o restaurar el proceso). **No** se confirmó cómo se definen las plantillas (condiciones, etapas), que están en el cliente de escritorio. El modelo de plantillas siguiente es **diseño propio**.

**Diseño propuesto.**
- *Plantilla de aprobación*: tipo de documento, usuarios originadores (o roles), activa, y una lista ordenada de **etapas**; cada etapa tiene aprobadores (usuarios o roles) y cuántas aprobaciones se requieren.
- *Condiciones*: expresiones simples sobre campos del documento (importe total, descuento, margen, límite de crédito excedido…). Si ninguna plantilla aplica, el documento se confirma directamente.
- *Instancia*: se crea al disparar; guarda un **instantáneo del documento** (borrador), estado (`pendiente`, `aprobada`, `rechazada`, `cancelada`), decisiones con usuario, fecha y comentario.
- *Reglas*: el autor no puede aprobar su propio documento; cada aprobador decide una vez por etapa; editar el borrador reinicia el proceso; toda decisión se audita.
- *Integración*: un puerto `IApprovalGate` en `Contracts`; cada módulo de documentos lo llama antes de confirmar. Así el motor no conoce los módulos y los módulos no conocen las plantillas.

**Pendiente.** Notificaciones (correo/en la aplicación), delegación, vencimiento de solicitudes, definición de condiciones desde la interfaz.
