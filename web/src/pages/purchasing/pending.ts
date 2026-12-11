import type { PurchaseOrderDto } from '../../api/types'

export type OrderLine = PurchaseOrderDto['lines'][number]

/** Lo que falta recibir o facturar de una línea de orden de compra (los servicios no pasan por almacén). */
export const toReceive = (l: OrderLine) => (l.kind === 'inventory' ? l.quantity - l.receivedQuantity : 0)
export const toBill = (l: OrderLine) => (l.kind === 'inventory' ? l.receivedQuantity : l.quantity) - l.billedQuantity
