import { CURRENCIES } from './api/types'

export function CurrencySelect({ value, onChange }: { value: string; onChange: (v: string) => void }) {
  return <select value={value} onChange={(e) => onChange(e.target.value)} aria-label="Moneda">{Object.entries(CURRENCIES).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
}

/** Código de moneda para anteponer a un importe; vacío en soles. */
export const cur = (code?: string) => (code && code !== 'PEN' ? `${code} ` : '')
