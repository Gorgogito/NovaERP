import type { ReactNode } from 'react'
import { Alert, Center, Loader } from '@mantine/core'
import { Navigate, Route, Routes } from 'react-router'
import { PurPerms, SalesPerms } from './api/types'
import { SessionProvider, useSession } from './session'
import Shell from './layout/Shell'
import { SECTIONS } from './layout/nav'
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
  ]
  return (
    <Shell>
      <Routes>
        <Route path="/" element={<Home />} />
        {routes.map((r) => <Route key={r.path} path={r.path} element={<Guard perm={r.perm}>{r.element}</Guard>} />)}
        {SECTIONS.flatMap((s) => s.pages).filter((p) => p.element).map((p) =>
          <Route key={p.path} path={p.path} element={<Guard perm={p.perm}><div className="legacy">{p.element}</div></Guard>} />)}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </Shell>
  )
}

export default function App() { return <SessionProvider><Routed /></SessionProvider> }
