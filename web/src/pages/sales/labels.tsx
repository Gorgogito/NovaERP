import { Badge } from '@mantine/core'
import { EDOC_STATUS, ORDER_STATUS } from '../../api/types'

export const ORDER_TYPE: Record<string, string> = { quotation: 'Cotización', order: 'Pedido' }
export const AFFECTATION: Record<string, string> = { taxed: 'Gravado', exempt: 'Exonerado', unaffected: 'Inafecto' }

const ORDER_COLOR: Record<string, string> = { draft: 'gray', pending_approval: 'yellow', confirmed: 'blue', invoiced: 'teal', converted: 'grape', cancelled: 'red' }
const EDOC_COLOR: Record<string, string> = { pending: 'yellow', accepted: 'teal', rejected: 'red', send_error: 'orange' }

export const OrderBadge = ({ status }: { status: string }) => <Badge color={ORDER_COLOR[status] ?? 'gray'} variant="light">{ORDER_STATUS[status] ?? status}</Badge>
export const EdocBadge = ({ status, voided }: { status: string; voided?: boolean }) =>
  <Badge color={voided ? 'gray' : EDOC_COLOR[status] ?? 'gray'} variant="light">{voided ? 'Anulado' : EDOC_STATUS[status] ?? status}</Badge>
