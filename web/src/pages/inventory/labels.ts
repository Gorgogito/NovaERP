import { MOVEMENT_KINDS } from '../../api/types'

export const kindName = (k: string) => MOVEMENT_KINDS.find(([v]) => v === k)?.[1] ?? (k === 'value_adjustment' ? 'Ajuste de valor' : k)
export const quantity = (n: number) => n.toLocaleString('es-PE', { maximumFractionDigits: 4 })
export const unitCost = (n: number) => n.toLocaleString('es-PE', { minimumFractionDigits: 2, maximumFractionDigits: 6 })
