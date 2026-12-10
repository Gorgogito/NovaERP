# NovaERP

ERP de uso libre (licencia [MIT](LICENSE)) para Perú, con distribución SaaS y on-premise.
Estado: **en desarrollo, no apto para producción.** Hay una primera versión de plataforma, contabilidad (PCGE), datos maestros y CRM, inventario, aprobaciones, ventas, compras, cobranzas y pagos, y facturación electrónica **solo contra un emulador del OSE (sin validez ante SUNAT)**. El tratamiento contable y tributario está sin validar por un contador.
Hay también una primera versión de libros electrónicos (PLE 5.1, 5.3 y 6.1; reemplazo SIRE de ventas y compras), sin validar con los programas de SUNAT.
Faltan: inventario permanente (PLE 12.1 y 13.1), moneda extranjera, detracciones, retenciones y percepciones, anticipos, importaciones, activos fijos, producción, servicio, recursos humanos y planilla, y el empaquetado SaaS / on-premise.

## Estructura
```
src/BuildingBlocks/   Money, Entity, IModule (sin dependencias de módulos)
src/Modules/<M>/      <M> (implementación) y <M>.Contracts (lo único que otros módulos pueden ver)
src/Host/NovaERP.Api  Host ASP.NET Core: registra los módulos, health checks, OpenAPI
tests/                Pruebas unitarias y de arquitectura (fronteras entre módulos)
web/                  React + TypeScript (Vite)
infra/                Dockerfiles, nginx, listas de licencias permitidas
docs/                 Análisis (01-08) y decisiones de arquitectura (docs/adr)
```

## Requisitos
.NET SDK 10 (ver `global.json`), Node 24, y opcionalmente Docker y PostgreSQL.

## Ejecutar
```bash
dotnet build NovaERP.slnx
dotnet test  NovaERP.slnx

# API (http://localhost:5271)
dotnet run --project src/Host/NovaERP.Api

# Web (http://localhost:5173, redirige /api y /health a la API)
cd web && npm install && npm run dev
```
Con base de datos, defina la cadena de conexión **fuera del repositorio**:
```bash
dotnet user-secrets init --project src/Host/NovaERP.Api
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=novaerp;Username=...;Password=..." --project src/Host/NovaERP.Api
```
Claves necesarias (también por user-secrets): `Jwt:SigningKey` (≥ 32 caracteres; sin ella el login queda deshabilitado) y `Provisioning:AdminKey` (sin ella no se pueden crear clientes).

**Crear un cliente** (una base PostgreSQL propia, con su administrador inicial):
```bash
curl -X POST http://localhost:5271/api/admin/tenants -H "X-Admin-Key: $PROVISIONING_ADMIN_KEY" -H "Content-Type: application/json" \
  -d '{"slug":"acme","name":"ACME S.A.C.","adminUsername":"jefe","adminPassword":"<12+ caracteres>"}'
```
Luego `POST /api/auth/login` con `{tenant, username, password}`.

`GET /health/live` indica que el proceso responde; `GET /health/ready` además comprueba PostgreSQL.

### Docker (sin verificar todavía)
```bash
cp .env.example .env        # complete POSTGRES_PASSWORD
docker compose up --build   # web en http://localhost:8080
```

## Reglas del proyecto
- Los módulos solo se ven por sus `Contracts` (se comprueba en `tests/NovaERP.ArchitectureTests`).
- Dinero siempre con `Money` (`decimal` + moneda); nunca `double`/`float`.
- **No se versionan secretos** (`.env`, certificados, cadenas de conexión). Ver `.gitignore`.
- Solo dependencias con licencia permisiva (ADR 0005); el CI audita licencias y vulnerabilidades.
- Cada regla de negocio tributaria o laboral cita su norma, y los parámetros (UIT, RMV, tasas) viven en tablas con vigencia, no en el código.
