import { fmt } from '../money'

const SYMBOL: Record<string, string> = { PEN: 'S/', USD: 'US$', EUR: '€' }
export const money = (n: number, currency = 'PEN') => `${SYMBOL[currency] ?? currency} ${fmt(n)}`
/** yyyy-mm-dd → dd/mm/yyyy, sin pasar por Date (evita desfases de zona horaria). */
export const date = (d: string | null | undefined) => (d ? d.slice(0, 10).split('-').reverse().join('/') : '—')
export const errorText = (x: unknown) => (x instanceof Error ? x.message : 'Error')
