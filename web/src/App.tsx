import { useState } from 'react'
import { SessionProvider, useSession } from './session'
import { Permissions, AccPerms, MdPerms, CrmPerms, InvPerms, SalesPerms, ApprPerms, EInvPerms, PurPerms, TreasuryPerms, BooksPerms } from './api/types'
import Login from './pages/Login'
import Users from './pages/Users'
import Roles from './pages/Roles'
import Audit from './pages/Audit'
import Currencies from './pages/Currencies'
import Series from './pages/Series'
import Parameters from './pages/Parameters'
import Udf from './pages/Udf'
import Accounts from './pages/Accounts'
import Entries from './pages/Entries'
import Periods from './pages/Periods'
import Reports from './pages/Reports'
import Partners from './pages/Partners'
import Items from './pages/Items'
import Crm from './pages/Crm'
import Warehouses from './pages/Warehouses'
import Stock from './pages/Stock'
import Movements from './pages/Movements'
import Sales from './pages/Sales'
import Approvals from './pages/Approvals'
import EInvoicing from './pages/EInvoicing'
import Purchasing from './pages/Purchasing'
import Treasury from './pages/Treasury'
import Books from './pages/Books'

type Page = 'users' | 'roles' | 'audit' | 'currencies' | 'series' | 'parameters' | 'udf' | 'accounts' | 'entries' | 'periods' | 'reports' | 'partners' | 'items' | 'crm' | 'warehouses' | 'stock' | 'movements' | 'sales' | 'approvals' | 'einvoicing' | 'purchasing' | 'treasury' | 'books'

function Shell() {
  const { me, ready, signOut, can } = useSession()
  const [page, setPage] = useState<Page>('users')
  if (!ready) return <p style={{ margin: '3rem' }}>Cargando…</p>
  if (!me) return <Login />
  const tabs: [Page, string, string][] = [['users', 'Usuarios', Permissions.UsersRead], ['roles', 'Roles', Permissions.RolesRead], ['audit', 'Auditoría', Permissions.AuditRead],
    ['currencies', 'Monedas', Permissions.SettingsRead], ['series', 'Series', Permissions.SettingsRead], ['parameters', 'Parámetros', Permissions.SettingsRead], ['udf', 'Campos', Permissions.SettingsRead],
    ['accounts', 'Plan de cuentas', AccPerms.AccountsRead], ['entries', 'Asientos', AccPerms.EntriesRead], ['periods', 'Periodos', AccPerms.EntriesRead], ['reports', 'Reportes', AccPerms.ReportsRead],
    ['partners', 'Socios', MdPerms.PartnersRead], ['items', 'Artículos', MdPerms.ItemsRead], ['crm', 'CRM', CrmPerms.Read],
    ['warehouses', 'Almacenes', InvPerms.Read], ['stock', 'Existencias', InvPerms.Read], ['movements', 'Movimientos', InvPerms.Read],
    ['sales', 'Ventas', SalesPerms.Read], ['purchasing', 'Compras', PurPerms.Read], ['treasury', 'Cobranzas y pagos', TreasuryPerms.Read], ['approvals', 'Aprobaciones', ApprPerms.Read], ['einvoicing', 'Fact. electrónica', EInvPerms.Read], ['books', 'Libros electrónicos', BooksPerms.Read]]
  const allowed = tabs.filter(([, , p]) => can(p))
  const current = allowed.find(([k]) => k === page) ?? allowed[0]
  const pages: Record<Page, React.ReactNode> = { users: <Users />, roles: <Roles />, audit: <Audit />, currencies: <Currencies />, series: <Series />, parameters: <Parameters />, udf: <Udf />, accounts: <Accounts />, entries: <Entries />, periods: <Periods />, reports: <Reports />, partners: <Partners />, items: <Items />, crm: <Crm />, warehouses: <Warehouses />, stock: <Stock />, movements: <Movements />, sales: <Sales />, approvals: <Approvals />, einvoicing: <EInvoicing />, purchasing: <Purchasing />, treasury: <Treasury />, books: <Books /> }
  return (
    <div style={{ fontFamily: 'system-ui, sans-serif', margin: '1.5rem auto', maxWidth: 960 }}>
      <header style={{ display: 'flex', gap: 12, alignItems: 'center', flexWrap: 'wrap' }}>
        <strong>NovaERP · {me.tenant}</strong>
        <nav style={{ display: 'flex', gap: 6, flex: '1 1 100%', order: 1, flexWrap: 'wrap' }}>{allowed.map(([k, label]) => <button key={k} onClick={() => setPage(k)} aria-current={current?.[0] === k}>{label}</button>)}</nav>
        <span style={{ marginLeft: 'auto' }}>{me.displayName}</span><button onClick={() => void signOut()}>Salir</button>
      </header>
      {!current ? <p>No tiene permisos para ningún módulo.</p> : pages[current[0]]}
    </div>
  )
}

export default function App() { return <SessionProvider><Shell /></SessionProvider> }
