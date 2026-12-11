import { Badge } from '@mantine/core'
import { PURCHASE_STATUS } from '../../api/types'

export const SUPPLIER_DOC: Record<string, string> = { '01': 'Factura', '14': 'Recibo de servicios' }
export const EXPENSE_DOC: Record<string, string> = { '01': 'Factura', '02': 'Recibo por honorarios', '03': 'Boleta de venta', '12': 'Ticket', '14': 'Recibo de servicios públicos' }

const COLOR: Record<string, string> = { draft: 'gray', pending_approval: 'yellow', confirmed: 'blue', closed: 'teal', cancelled: 'red' }
export const PurchaseBadge = ({ status }: { status: string }) => <Badge color={COLOR[status] ?? 'gray'} variant="light">{PURCHASE_STATUS[status] ?? status}</Badge>
export const RecordBadge = ({ reversed, feminine }: { reversed: boolean; feminine?: boolean }) =>
  <Badge color={reversed ? 'gray' : 'teal'} variant="light">{(reversed ? 'Anulad' : 'Registrad') + (feminine ? 'a' : 'o')}</Badge>
