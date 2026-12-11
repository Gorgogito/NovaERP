import { PurPerms } from '../../api/types'
import SetupPage from '../../ui/SetupPage'

const LABELS: Record<string, string> = {
  'tax.igv_rate': 'Tasa del IGV', 'purchase.account.purchases': 'Compras de mercaderías', 'purchase.account.stock_variation': 'Variación de existencias',
  'purchase.account.inventory': 'Existencias', 'purchase.account.igv': 'IGV por recuperar', 'purchase.account.received_not_invoiced': 'Recibido sin facturar',
  'purchase.account.payable': 'Cuentas por pagar', 'purchase.account.services': 'Gastos por servicios', 'purchase.account.cost_of_sales': 'Costo de ventas',
  'purchase.account.fees_payable': 'Honorarios por pagar', 'purchase.account.fees_withholding': 'Retención de cuarta categoría',
  'tax.fees_withholding_rate': 'Tasa de retención de cuarta categoría', 'tax.fees_withholding_from': 'Recibos con retención (mayores a S/)',
}

export default function PurchasingSetup() {
  return <SetupPage title="Configuración de compras" area="compras" back={{ to: '/compras', label: 'Compras' }} api="/api/purchasing" perm={PurPerms.Setup} labels={LABELS} />
}
