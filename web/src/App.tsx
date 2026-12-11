import type { ReactNode } from 'react'
import { Alert, Center, Loader } from '@mantine/core'
import { Navigate, Route, Routes } from 'react-router'
import { ApprPerms, CrmPerms, EInvPerms, Permissions, AccPerms, BooksPerms, InvPerms, MdPerms, PurPerms, SalesPerms, TreasuryPerms } from './api/types'
import { SessionProvider, useSession } from './session'
import Shell from './layout/Shell'
import Login from './pages/Login'
import Home from './pages/Home'
import SalesList from './pages/sales/SalesList'
import OrderForm from './pages/sales/OrderForm'
import OrderView from './pages/sales/OrderView'
import InvoiceView from './pages/sales/InvoiceView'
import SalesSetup from './pages/sales/SalesSetup'
import PurchasingList from './pages/purchasing/PurchasingList'
import PurchaseOrderForm from './pages/purchasing/OrderForm'
import PurchaseOrderView from './pages/purchasing/OrderView'
import PurchaseInvoiceView from './pages/purchasing/InvoiceView'
import ExpenseForm from './pages/purchasing/ExpenseForm'
import PurchasingSetup from './pages/purchasing/PurchasingSetup'
import OpenItems from './pages/treasury/OpenItems'
import PaymentForm from './pages/treasury/PaymentForm'
import CashAccounts from './pages/treasury/CashAccounts'
import CashAccountView from './pages/treasury/CashAccountView'
import Openings from './pages/treasury/Openings'
import Stock from './pages/inventory/Stock'
import Kardex from './pages/inventory/Kardex'
import Movements from './pages/inventory/Movements'
import MovementForm from './pages/inventory/MovementForm'
import MovementView from './pages/inventory/MovementView'
import Warehouses from './pages/inventory/Warehouses'
import Partners from './pages/masterdata/Partners'
import PartnerForm from './pages/masterdata/PartnerForm'
import PartnerView from './pages/masterdata/PartnerView'
import Items from './pages/masterdata/Items'
import ItemForm from './pages/masterdata/ItemForm'
import Accounts from './pages/accounting/Accounts'
import Entries from './pages/accounting/Entries'
import EntryForm from './pages/accounting/EntryForm'
import EntryView from './pages/accounting/EntryView'
import Periods from './pages/accounting/Periods'
import Reports from './pages/accounting/Reports'
import Books from './pages/accounting/Books'
import Users from './pages/settings/Users'
import Roles from './pages/settings/Roles'
import Audit from './pages/settings/Audit'
import Currencies from './pages/settings/Currencies'
import Series from './pages/settings/Series'
import Parameters from './pages/settings/Parameters'
import Udf from './pages/settings/Udf'
import Approvals from './pages/approvals/Approvals'
import Crm from './pages/crm/Crm'
import EInvoicing from './pages/einvoicing/EInvoicing'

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
      <Routes>
        <Route path="/" element={<Home />} />
        {routes.map((r) => <Route key={r.path} path={r.path} element={<Guard perm={r.perm}>{r.element}</Guard>} />)}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </Shell>
  )
}

export default function App() { return <SessionProvider><Routed /></SessionProvider> }
