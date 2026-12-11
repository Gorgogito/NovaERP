import { SalesPerms } from '../../api/types'
import SetupPage from '../../ui/SetupPage'

const LABELS: Record<string, string> = {
  'tax.igv_rate': 'Tasa del IGV', 'sales.account.receivable': 'Cuenta por cobrar', 'sales.account.revenue_goods': 'Ingresos por mercaderías',
  'sales.account.revenue_services': 'Ingresos por servicios', 'sales.account.igv': 'IGV por pagar', 'sales.account.cogs': 'Costo de ventas',
  'sales.account.inventory': 'Existencias', 'sales.account.interest_income': 'Ingresos por intereses', 'sales.account.penalty_income': 'Ingresos por penalidades',
  'sales.boleta.id_threshold': 'Boleta que exige identificar al cliente (desde S/)',
}

export default function SalesSetup() {
  return <SetupPage title="Configuración de ventas" area="ventas" back={{ to: '/ventas', label: 'Ventas' }} api="/api/sales" perm={SalesPerms.Setup} labels={LABELS} />
}
