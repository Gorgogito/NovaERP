/** Nombres legibles de los permisos, agrupados por módulo (el código sigue visible junto a cada uno). */
export const MODULES: Record<string, string> = {
  sales: 'Ventas', purchasing: 'Compras', inventory: 'Inventario', treasury: 'Finanzas (cobros, pagos y caja)', accounting: 'Contabilidad', books: 'Libros electrónicos',
  masterdata: 'Maestros', einvoicing: 'Facturación electrónica', approvals: 'Aprobaciones', crm: 'CRM', platform: 'Configuración y seguridad',
}

const ACTIONS: Record<string, string> = {
  'sales.read': 'Ver pedidos, cotizaciones y comprobantes', 'sales.manage': 'Crear y editar pedidos y cotizaciones', 'sales.confirm': 'Confirmar pedidos', 'sales.invoice': 'Emitir facturas, boletas y notas',
  'sales.void': 'Anular comprobantes', 'sales.setup': 'Configurar cuentas de ventas',
  'purchasing.read': 'Ver órdenes y facturas de compra', 'purchasing.manage': 'Crear y editar órdenes de compra', 'purchasing.confirm': 'Confirmar órdenes', 'purchasing.receive': 'Recibir mercadería',
  'purchasing.bill': 'Registrar facturas, gastos e importaciones', 'purchasing.reverse': 'Anular documentos de compra', 'purchasing.setup': 'Configurar cuentas de compras',
  'inventory.read': 'Ver existencias y movimientos', 'inventory.manage': 'Administrar almacenes', 'inventory.post': 'Registrar movimientos de inventario',
  'treasury.read': 'Ver cobranzas, pagos y caja', 'treasury.collect': 'Registrar cobros', 'treasury.pay': 'Registrar pagos', 'treasury.reconcile': 'Conciliar con el extracto bancario',
  'treasury.reverse': 'Anular cobros y pagos', 'treasury.setup': 'Administrar cajas, bancos y saldos iniciales',
  'accounting.accounts.read': 'Ver el plan de cuentas', 'accounting.accounts.manage': 'Administrar el plan de cuentas', 'accounting.entries.read': 'Ver asientos y periodos', 'accounting.entries.post': 'Registrar y revertir asientos',
  'accounting.periods.manage': 'Cerrar y reabrir periodos', 'accounting.reports.read': 'Ver reportes contables',
  'books.read': 'Ver libros electrónicos', 'books.generate': 'Generar libros y anotar su presentación',
  'masterdata.partners.read': 'Ver clientes y proveedores', 'masterdata.partners.manage': 'Administrar clientes y proveedores', 'masterdata.items.read': 'Ver artículos', 'masterdata.items.manage': 'Administrar artículos',
  'einvoicing.read': 'Ver comprobantes electrónicos', 'einvoicing.send': 'Enviar comprobantes y resúmenes', 'einvoicing.setup': 'Editar los datos del emisor',
  'approvals.read': 'Ver aprobaciones', 'approvals.decide': 'Aprobar o rechazar solicitudes', 'approvals.manage': 'Administrar plantillas de aprobación',
  'crm.read': 'Ver oportunidades', 'crm.manage': 'Administrar oportunidades',
  'platform.users.read': 'Ver usuarios', 'platform.users.manage': 'Crear y editar usuarios', 'platform.roles.read': 'Ver roles', 'platform.roles.manage': 'Crear, editar y eliminar roles',
  'platform.audit.read': 'Ver la auditoría', 'platform.settings.read': 'Ver monedas, series y parámetros', 'platform.settings.manage': 'Administrar monedas, series, parámetros y campos',
}

export const permissionLabel = (code: string) => ACTIONS[code] ?? code
export const moduleOf = (code: string) => code.split('.')[0]

/** Los permisos del catálogo agrupados por módulo, en el orden de MODULES. */
export function group(codes: string[]): { module: string; label: string; codes: string[] }[] {
  return Object.entries(MODULES).map(([module, label]) => ({ module, label, codes: codes.filter((c) => moduleOf(c) === module) })).filter((g) => g.codes.length > 0)
}
