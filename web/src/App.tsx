import { lazy, Suspense, type ReactNode } from 'react'
import { Alert, Center, Loader } from '@mantine/core'
import { Navigate, Route, Routes } from 'react-router'
import { ApprPerms, CrmPerms, EInvPerms, Permissions, AccPerms, BooksPerms, InvPerms, MdPerms, PurPerms, SalesPerms, TreasuryPerms } from './api/types'
import { SessionProvider, useSession } from './session'
import Shell from './layout/Shell'
import Login from './pages/Login'
import Home from './pages/Home'
const SalesList = lazy(() => import('./pages/sales/SalesList'))
const OrderForm = lazy(() => import('./pages/sales/OrderForm'))
const OrderView = lazy(() => import('./pages/sales/OrderView'))
const InvoiceView = lazy(() => import('./pages/sales/InvoiceView'))
const SalesSetup = lazy(() => import('./pages/sales/SalesSetup'))
const PurchasingList = lazy(() => import('./pages/purchasing/PurchasingList'))
const PurchaseOrderForm = lazy(() => import('./pages/purchasing/OrderForm'))
const PurchaseOrderView = lazy(() => import('./pages/purchasing/OrderView'))
const PurchaseInvoiceView = lazy(() => import('./pages/purchasing/InvoiceView'))
const ExpenseForm = lazy(() => import('./pages/purchasing/ExpenseForm'))
const PurchasingSetup = lazy(() => import('./pages/purchasing/PurchasingSetup'))
const OpenItems = lazy(() => import('./pages/treasury/OpenItems'))
const PaymentForm = lazy(() => import('./pages/treasury/PaymentForm'))
const CashAccounts = lazy(() => import('./pages/treasury/CashAccounts'))
const CashAccountView = lazy(() => import('./pages/treasury/CashAccountView'))
const Openings = lazy(() => import('./pages/treasury/Openings'))
const Stock = lazy(() => import('./pages/inventory/Stock'))
const Kardex = lazy(() => import('./pages/inventory/Kardex'))
const Movements = lazy(() => import('./pages/inventory/Movements'))
const MovementForm = lazy(() => import('./pages/inventory/MovementForm'))
const MovementView = lazy(() => import('./pages/inventory/MovementView'))
const Warehouses = lazy(() => import('./pages/inventory/Warehouses'))
const Partners = lazy(() => import('./pages/masterdata/Partners'))
const PartnerForm = lazy(() => import('./pages/masterdata/PartnerForm'))
const PartnerView = lazy(() => import('./pages/masterdata/PartnerView'))
const Items = lazy(() => import('./pages/masterdata/Items'))
const ItemForm = lazy(() => import('./pages/masterdata/ItemForm'))
const Accounts = lazy(() => import('./pages/accounting/Accounts'))
const Entries = lazy(() => import('./pages/accounting/Entries'))
const EntryForm = lazy(() => import('./pages/accounting/EntryForm'))
const EntryView = lazy(() => import('./pages/accounting/EntryView'))
const Periods = lazy(() => import('./pages/accounting/Periods'))
const Reports = lazy(() => import('./pages/accounting/Reports'))
const Books = lazy(() => import('./pages/accounting/Books'))
const Users = lazy(() => import('./pages/settings/Users'))
const Roles = lazy(() => import('./pages/settings/Roles'))
const Audit = lazy(() => import('./pages/settings/Audit'))
const Currencies = lazy(() => import('./pages/settings/Currencies'))
const Series = lazy(() => import('./pages/settings/Series'))
const Parameters = lazy(() => import('./pages/settings/Parameters'))
const Udf = lazy(() => import('./pages/settings/Udf'))
const Approvals = lazy(() => import('./pages/approvals/Approvals'))
const Crm = lazy(() => import('./pages/crm/Crm'))
const EInvoicing = lazy(() => import('./pages/einvoicing/EInvoicing'))

function Guard({ perm, children }: { perm: string; children: ReactNode }) {
  const { can } = useSession()
  return can(perm) ? children : <Alert color="yellow" title="Sin permiso">Su usuario no tiene acceso a esta pantalla.</Alert>
}

function Routed() {
  const { me, ready } = useSession()
  if (!ready) return <Center h="100vh"><Loader /></Center>
  if (!me) return <Login />
  // Pantallas ya migradas: ruta, permiso y contenido.
  const routes = [
    { path: '/ventas', perm: SalesPerms.Read, element: <SalesList tab="orders" /> },
    { path: '/ventas/comprobantes', perm: SalesPerms.Read, element: <SalesList tab="invoices" /> },
    { path: '/ventas/comprobantes/:id', perm: SalesPerms.Read, element: <InvoiceView /> },
    { path: '/ventas/pedidos/nuevo', perm: SalesPerms.Manage, element: <OrderForm /> },
    { path: '/ventas/pedidos/:id', perm: SalesPerms.Read, element: <OrderView /> },
    { path: '/ventas/pedidos/:id/editar', perm: SalesPerms.Manage, element: <OrderForm /> },
    { path: '/ventas/configuracion', perm: SalesPerms.Read, element: <SalesSetup /> },
    { path: '/compras', perm: PurPerms.Read, element: <PurchasingList tab="orders" /> },
    { path: '/compras/facturas', perm: PurPerms.Read, element: <PurchasingList tab="invoices" /> },
    { path: '/compras/facturas/:id', perm: PurPerms.Read, element: <PurchaseInvoiceView /> },
    { path: '/compras/gastos', perm: PurPerms.Read, element: <PurchasingList tab="expenses" /> },
    { path: '/compras/gastos/nuevo', perm: PurPerms.Bill, element: <ExpenseForm /> },
    { path: '/compras/ordenes/nueva', perm: PurPerms.Manage, element: <PurchaseOrderForm /> },
    { path: '/compras/ordenes/:id', perm: PurPerms.Read, element: <PurchaseOrderView /> },
    { path: '/compras/ordenes/:id/editar', perm: PurPerms.Manage, element: <PurchaseOrderForm /> },
    { path: '/compras/configuracion', perm: PurPerms.Read, element: <PurchasingSetup /> },
    { path: '/inventario/existencias', perm: InvPerms.Read, element: <Stock /> },
    { path: '/inventario/kardex/:itemId/:warehouseId', perm: InvPerms.Read, element: <Kardex /> },
    { path: '/inventario/movimientos', perm: InvPerms.Read, element: <Movements /> },
    { path: '/inventario/movimientos/nuevo', perm: InvPerms.Post, element: <MovementForm /> },
    { path: '/inventario/movimientos/:id', perm: InvPerms.Read, element: <MovementView /> },
    { path: '/inventario/almacenes', perm: InvPerms.Read, element: <Warehouses /> },
    { path: '/maestros/socios', perm: MdPerms.PartnersRead, element: <Partners /> },
    { path: '/maestros/socios/nuevo', perm: MdPerms.PartnersManage, element: <PartnerForm /> },
    { path: '/maestros/socios/:id', perm: MdPerms.PartnersRead, element: <PartnerView /> },
    { path: '/maestros/socios/:id/editar', perm: MdPerms.PartnersManage, element: <PartnerForm /> },
    { path: '/maestros/articulos', perm: MdPerms.ItemsRead, element: <Items /> },
    { path: '/maestros/articulos/nuevo', perm: MdPerms.ItemsManage, element: <ItemForm /> },
    { path: '/maestros/articulos/:id', perm: MdPerms.ItemsManage, element: <ItemForm /> },
    { path: '/contabilidad/plan', perm: AccPerms.AccountsRead, element: <Accounts /> },
    { path: '/contabilidad/asientos', perm: AccPerms.EntriesRead, element: <Entries /> },
    { path: '/contabilidad/asientos/nuevo', perm: AccPerms.EntriesPost, element: <EntryForm /> },
    { path: '/contabilidad/asientos/:id', perm: AccPerms.EntriesRead, element: <EntryView /> },
    { path: '/contabilidad/periodos', perm: AccPerms.EntriesRead, element: <Periods /> },
    { path: '/contabilidad/reportes', perm: AccPerms.ReportsRead, element: <Reports /> },
    { path: '/contabilidad/libros', perm: BooksPerms.Read, element: <Books /> },
    { path: '/configuracion/usuarios', perm: Permissions.UsersRead, element: <Users /> },
    { path: '/configuracion/roles', perm: Permissions.RolesRead, element: <Roles /> },
    { path: '/configuracion/auditoria', perm: Permissions.AuditRead, element: <Audit /> },
    { path: '/configuracion/monedas', perm: Permissions.SettingsRead, element: <Currencies /> },
    { path: '/configuracion/series', perm: Permissions.SettingsRead, element: <Series /> },
    { path: '/configuracion/parametros', perm: Permissions.SettingsRead, element: <Parameters /> },
    { path: '/configuracion/campos', perm: Permissions.SettingsRead, element: <Udf /> },
    { path: '/aprobaciones', perm: ApprPerms.Read, element: <Approvals /> },
    { path: '/crm', perm: CrmPerms.Read, element: <Crm /> },
    { path: '/facturacion', perm: EInvPerms.Read, element: <EInvoicing /> },
    { path: '/cobranzas', perm: TreasuryPerms.Read, element: <OpenItems kind="receivable" /> },
    { path: '/cobranzas/nuevo', perm: TreasuryPerms.Collect, element: <PaymentForm kind="receivable" /> },
    { path: '/pagos', perm: TreasuryPerms.Read, element: <OpenItems kind="payable" /> },
    { path: '/pagos/nuevo', perm: TreasuryPerms.Pay, element: <PaymentForm kind="payable" /> },
    { path: '/caja', perm: TreasuryPerms.Read, element: <CashAccounts /> },
    { path: '/caja/:id', perm: TreasuryPerms.Read, element: <CashAccountView /> },
    { path: '/saldos-iniciales', perm: TreasuryPerms.Setup, element: <Openings /> },
  ]
  return (
    <Shell>
      <Suspense fallback={<Center h="50vh"><Loader /></Center>}>
      <Routes>
        <Route path="/" element={<Home />} />
        {routes.map((r) => <Route key={r.path} path={r.path} element={<Guard perm={r.perm}>{r.element}</Guard>} />)}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
      </Suspense>
    </Shell>
  )
}

export default function App() { return <SessionProvider><Routed /></SessionProvider> }
