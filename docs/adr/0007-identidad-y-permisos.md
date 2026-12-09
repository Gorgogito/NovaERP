# ADR 0007 · Identidad, sesiones y permisos

- **Estado:** aceptada · **Fecha:** 2026-12-09

**Decisión.**
- **Un usuario pertenece a un cliente (tenant)**; vive en la base de ese cliente. El login recibe `{tenant, username, password}`.
- **Contraseñas:** PBKDF2 con sal (`PasswordHasher` del framework). Política: ≥ 12 caracteres, no contener el nombre de usuario, no ser trivial. Bloqueo de 15 min tras 5 intentos fallidos.
- **Sin enumeración:** cliente inexistente, usuario inexistente/inactivo/bloqueado y clave errónea devuelven la misma respuesta 401 (y se iguala el tiempo con un hash falso).
- **Tokens:** acceso JWT de 15 min (HS256, clave ≥ 32 bytes en configuración, nunca en el repositorio) con los permisos como claims; **refresh token opaco** de 7 días, guardado solo como hash SHA-256, de **un solo uso** con rotación. Reusar uno ya usado **revoca todas las sesiones** del usuario. Cambiar la clave o desactivar al usuario revoca sus sesiones.
- **Permisos:** `módulo.recurso.acción`, catálogo en el `Contracts` de cada módulo; un rol es un conjunto de permisos; el rol de sistema `admin` concede todos (presentes y futuros). Una política de autorización por permiso.
- **Salvaguardas:** no se puede dejar al cliente sin un administrador activo; los roles de sistema no se editan ni se borran.
- **Sin clave JWT configurada**, la autenticación queda deshabilitada (seguro por defecto).

**Limitaciones conocidas (pendientes).**
- Los permisos viajan en el token: un cambio de rol se refleja al renovar (máx. 15 min). Aceptable por ahora.
- No hay limitación de tasa por IP, MFA, recuperación de contraseña por correo, ni cambio de clave por el propio usuario (solo por un administrador).
- El catálogo de permisos solo incluye los de Platform; cada módulo nuevo debe registrar los suyos (hoy está fijo en el módulo).
