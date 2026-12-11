import type { ReactNode } from 'react'
import { IconBook2, IconBuildingBank, IconCash, IconHome, IconPackage, IconSettings, IconShoppingCart, IconTags, type Icon } from '@tabler/icons-react'
import { Permissions, AccPerms, MdPerms, CrmPerms, InvPerms, SalesPerms, ApprPerms, EInvPerms, PurPerms, TreasuryPerms, BooksPerms } from '../api/types'
import Users from '../pages/Users'
import Roles from '../pages/Roles'
import Audit from '../pages/Audit'
import Currencies from '../pages/Currencies'
import Series from '../pages/Series'
import Parameters from '../pages/Parameters'
import Udf from '../pages/Udf'
import Accounts from '../pages/Accounts'
import Entries from '../pages/Entries'
import Periods from '../pages/Periods'
import Reports from '../pages/Reports'
import Partners from '../pages/Partners'
import Items from '../pages/Items'
import Crm from '../pages/Crm'
import Warehouses from '../pages/Warehouses'
import Stock from '../pages/Stock'
import Movements from '../pages/Movements'
import Approvals from '../pages/Approvals'
import EInvoicing from '../pages/EInvoicing'
import Books from '../pages/Books'

export interface NavPage { path: string; label: string; perm: string; element?: ReactNode }
export interface NavSection { label: string; icon: Icon; path?: string; pages: NavPage[] }

/** Menú por áreas. Las páginas sin `element` tienen sus propias rutas en App (ya migradas). */
export const SECTIONS: NavSection[] = [
  { label: 'Inicio', icon: IconHome, path: '/', pages: [] },
  { label: 'Ventas', icon: IconTags, pages: [
    { path: '/ventas', label: 'Pedidos y cotizaciones', perm: SalesPerms.Read },
    { path: '/ventas/comprobantes', label: 'Facturas y boletas', perm: SalesPerms.Read },
    { path: '/facturacion', label: 'Facturación electrónica', perm: EInvPerms.Read, element: <EInvoicing /> },
    { path: '/crm', label: 'Oportunidades (CRM)', perm: CrmPerms.Read, element: <Crm /> },
  ] },
  { label: 'Compras', icon: IconShoppingCart, pages: [
    { path: '/compras', label: 'Órdenes de compra', perm: PurPerms.Read },
    { path: '/compras/facturas', label: 'Facturas de proveedores', perm: PurPerms.Read },
    { path: '/compras/gastos', label: 'Gastos', perm: PurPerms.Read },
  ] },
  { label: 'Inventario', icon: IconPackage, pages: [
    { path: '/inventario/existencias', label: 'Existencias', perm: InvPerms.Read, element: <Stock /> },
    { path: '/inventario/movimientos', label: 'Movimientos', perm: InvPerms.Read, element: <Movements /> },
    { path: '/inventario/almacenes', label: 'Almacenes', perm: InvPerms.Read, element: <Warehouses /> },
  ] },
  { label: 'Finanzas', icon: IconCash, pages: [
    { path: '/cobranzas', label: 'Cobranzas', perm: TreasuryPerms.Read },
    { path: '/pagos', label: 'Pagos', perm: TreasuryPerms.Read },
    { path: '/caja', label: 'Caja y bancos', perm: TreasuryPerms.Read },
    { path: '/saldos-iniciales', label: 'Saldos iniciales', perm: TreasuryPerms.Setup },
    { path: '/aprobaciones', label: 'Aprobaciones', perm: ApprPerms.Read, element: <Approvals /> },
  ] },
  { label: 'Contabilidad', icon: IconBook2, pages: [
    { path: '/contabilidad/plan', label: 'Plan de cuentas', perm: AccPerms.AccountsRead, element: <Accounts /> },
    { path: '/contabilidad/asientos', label: 'Asientos', perm: AccPerms.EntriesRead, element: <Entries /> },
    { path: '/contabilidad/periodos', label: 'Periodos', perm: AccPerms.EntriesRead, element: <Periods /> },
    { path: '/contabilidad/reportes', label: 'Reportes', perm: AccPerms.ReportsRead, element: <Reports /> },
    { path: '/contabilidad/libros', label: 'Libros electrónicos', perm: BooksPerms.Read, element: <Books /> },
  ] },
  { label: 'Maestros', icon: IconBuildingBank, pages: [
    { path: '/maestros/socios', label: 'Clientes y proveedores', perm: MdPerms.PartnersRead, element: <Partners /> },
    { path: '/maestros/articulos', label: 'Artículos', perm: MdPerms.ItemsRead, element: <Items /> },
  ] },
  { label: 'Configuración', icon: IconSettings, pages: [
    { path: '/configuracion/usuarios', label: 'Usuarios', perm: Permissions.UsersRead, element: <Users /> },
    { path: '/configuracion/roles', label: 'Roles', perm: Permissions.RolesRead, element: <Roles /> },
    { path: '/configuracion/auditoria', label: 'Auditoría', perm: Permissions.AuditRead, element: <Audit /> },
    { path: '/configuracion/monedas', label: 'Monedas', perm: Permissions.SettingsRead, element: <Currencies /> },
    { path: '/configuracion/series', label: 'Series', perm: Permissions.SettingsRead, element: <Series /> },
    { path: '/configuracion/parametros', label: 'Parámetros', perm: Permissions.SettingsRead, element: <Parameters /> },
    { path: '/configuracion/campos', label: 'Campos', perm: Permissions.SettingsRead, element: <Udf /> },
  ] },
]
