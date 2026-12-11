import type { ReactNode } from 'react'
import { Alert, Center, Loader } from '@mantine/core'
import { Navigate, Route, Routes } from 'react-router'
import { SalesPerms } from './api/types'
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

function Guard({ perm, children }: { perm: string; children: ReactNode }) {
  const { can } = useSession()
  return can(perm) ? children : <Alert color="yellow" title="Sin permiso">Su usuario no tiene acceso a esta pantalla.</Alert>
}

function Routed() {
  const { me, ready } = useSession()
  if (!ready) return <Center h="100vh"><Loader /></Center>
  if (!me) return <Login />
  const sales: [string, string, ReactNode][] = [
    ['/ventas', SalesPerms.Read, <SalesList tab="orders" />],
    ['/ventas/comprobantes', SalesPerms.Read, <SalesList tab="invoices" />],
    ['/ventas/comprobantes/:id', SalesPerms.Read, <InvoiceView />],
    ['/ventas/pedidos/nuevo', SalesPerms.Manage, <OrderForm />],
    ['/ventas/pedidos/:id', SalesPerms.Read, <OrderView />],
    ['/ventas/pedidos/:id/editar', SalesPerms.Manage, <OrderForm />],
    ['/ventas/configuracion', SalesPerms.Read, <SalesSetup />],
  ]
  return (
    <Shell>
      <Routes>
        <Route path="/" element={<Home />} />
        {sales.map(([path, perm, element]) => <Route key={path} path={path} element={<Guard perm={perm}>{element}</Guard>} />)}
        {SECTIONS.flatMap((s) => s.pages).filter((p) => p.element).map((p) =>
          <Route key={p.path} path={p.path} element={<Guard perm={p.perm}><div className="legacy">{p.element}</div></Guard>} />)}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </Shell>
  )
}

export default function App() { return <SessionProvider><Routed /></SessionProvider> }
