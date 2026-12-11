import { useState, type FormEvent } from 'react'
import { useSession } from '../session'
import { todayPe } from '../dates'
import type { PartnerSummary } from '../api/types'

const empty = { customsCode: '118', damNumber: '', invoiceNumber: '', invoiceDate: '', customsPartnerId: '', freightInsurance: '', duties: '', igv: '', perception: '' }

/** Nacionalización con DAM de toda la mercadería pendiente de una orden en moneda extranjera. */
export default function ImportForm({ orderId, currency, suppliers, onDone }: { orderId: string; currency: string; suppliers: PartnerSummary[]; onDone: () => Promise<unknown> }) {
  const { api } = useSession()
  const [f, setF] = useState(empty)
  const [err, setErr] = useState<string | null>(null)
  const set = (p: Partial<typeof empty>) => setF({ ...f, ...p })
  const amount = (k: 'freightInsurance' | 'duties' | 'igv' | 'perception', label: string) =>
    <input inputMode="decimal" placeholder={label} value={f[k]} onChange={(e) => set({ [k]: e.target.value })} />
  const submit = async (e: FormEvent) => {
    e.preventDefault(); setErr(null)
    try {
      await api.request(`/api/purchasing/orders/${orderId}/imports`, { method: 'POST', body: {
        ...f, date: todayPe(), invoiceDate: f.invoiceDate || todayPe(), lines: null,
        freightInsurance: Number(f.freightInsurance) || 0, duties: Number(f.duties) || 0, igv: Number(f.igv) || 0, perception: Number(f.perception) || 0,
      } })
      setF(empty); await onDone()
    } catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }
  return <fieldset style={{ margin: '8px 0' }}><legend>Importación (DAM)</legend>
    {err && <p role="alert">{err}</p>}
    <form onSubmit={(e) => void submit(e)} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
      <input placeholder="Aduana" value={f.customsCode} onChange={(e) => set({ customsCode: e.target.value })} maxLength={3} required style={{ width: 60 }} />
      <input placeholder="Número de DAM" value={f.damNumber} onChange={(e) => set({ damNumber: e.target.value })} maxLength={6} required />
      <input placeholder="Factura del exterior" value={f.invoiceNumber} onChange={(e) => set({ invoiceNumber: e.target.value })} maxLength={20} required />
      <label>Fecha de la factura <input type="date" value={f.invoiceDate} onChange={(e) => set({ invoiceDate: e.target.value })} required /></label>
      {amount('freightInsurance', `Flete y seguro (${currency})`)}
      {amount('duties', 'Aranceles (soles)')}
      {amount('igv', 'IGV de aduana (soles)')}
      {amount('perception', 'Percepción (soles)')}
      <select value={f.customsPartnerId} onChange={(e) => set({ customsPartnerId: e.target.value })} required aria-label="A quién se pagan los tributos">
        <option value="">Tributos a pagar a…</option>{suppliers.map((s) => <option key={s.id} value={s.id}>{s.legalName}</option>)}
      </select>
      <button>Registrar importación</button>
    </form>
    <small>Ingresa toda la mercadería pendiente al costo en soles (FOB, flete, seguro y aranceles) al tipo de cambio venta del día.</small>
  </fieldset>
}
