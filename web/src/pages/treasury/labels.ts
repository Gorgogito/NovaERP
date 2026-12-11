import type { OpenItemDto } from '../../api/types'
import { SUPPLIER_OR_SALE_DOC } from '../../api/types'

export type Kind = 'receivable' | 'payable'

export const KINDS: Record<Kind, { title: string; base: string; verb: string; noun: string; partner: string; method: string }> = {
  receivable: { title: 'Cobranzas', base: '/cobranzas', verb: 'Registrar cobro', noun: 'Cobro', partner: 'Cliente', method: 'cobro' },
  payable: { title: 'Pagos', base: '/pagos', verb: 'Registrar pago', noun: 'Pago', partner: 'Proveedor', method: 'pago' },
}

export const docName = (i: Pick<OpenItemDto, 'docType' | 'number'>) => `${SUPPLIER_OR_SALE_DOC[i.docType] ?? i.docType} ${i.number}`
