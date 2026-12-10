import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { todayPe } from '../dates'
import { PurPerms, type AccountDto, type ExpenseDto, type PartnerSummary } from '../api/types'
import DetractionSelect from './DetractionSelect'

const TYPES: Record<string, string> = { '01': 'Factura', '02': 'Recibo por honorarios', '03': 'Boleta de venta', '12': 'Ticket', '14': 'Recibo de servicios públicos' }
const empty = () => ({ partnerId: '', docTypeCode: '01', series: '', number: '', issueDate: todayPe(), accountCode: '', description: '', amount: '', taxed: true, withholdingSuspended: false, detractionCode: '', referenceValue: '' })

/** Gastos que no pasan por orden de compra. */
export default function Expenses({ suppliers }: { suppliers: PartnerSummary[] }) {
  const { api, can } = useSession()
  const list = useLoad<ExpenseDto>('/api/purchasing/expenses')
  const [f, setF] = useState(empty)
  const accounts = useLoad<AccountDto>('/api/accounting/accounts?onlyActive=true')
  const expenseAccounts = accounts.data.filter((a) => a.isPosting && a.code.startsWith('6'))
  const credit = f.docTypeCode === '01' || f.docTypeCode === '14'
  const submit = (e: FormEvent) => { e.preventDefault(); void list.act(async () => {
    await api.request('/api/purchasing/expenses', { method: 'POST', body: { ...f, amount: Number(f.amount), taxed: credit && f.taxed, detractionCode: f.docTypeCode === '01' ? f.detractionCode || null : null, referenceValue: f.docTypeCode === '01' && f.detractionCode === '027' && f.referenceValue.trim() !== '' ? Number(f.referenceValue) : null, dueDate: null, postingDate: null, igv: null } })
    setF(empty())
  }) }

  return (
    <div style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0' }}>
      <strong>Gastos sin orden de compra</strong>
      <Err msg={list.err} />
      {can(PurPerms.Bill) && <form onSubmit={submit} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', margin: '8px 0' }}>
        <select value={f.partnerId} onChange={(e) => setF({ ...f, partnerId: e.target.value })} required aria-label="Proveedor del gasto"><option value="">Proveedor…</option>{suppliers.filter((p) => p.isActive).map((p) => <option key={p.id} value={p.id}>{p.legalName}</option>)}</select>
        <select value={f.docTypeCode} onChange={(e) => setF({ ...f, docTypeCode: e.target.value })} aria-label="Tipo de comprobante">{Object.entries(TYPES).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
        <input placeholder="Serie" value={f.series} onChange={(e) => setF({ ...f, series: e.target.value.toUpperCase() })} maxLength={4} required style={{ width: 70 }} />
        <input placeholder="Número" value={f.number} onChange={(e) => setF({ ...f, number: e.target.value })} maxLength={8} required style={{ width: 100 }} />
        <label>Emisión <input type="date" value={f.issueDate} onChange={(e) => setF({ ...f, issueDate: e.target.value })} required /></label>
        {expenseAccounts.length > 0
          ? <select value={f.accountCode} onChange={(e) => setF({ ...f, accountCode: e.target.value })} required aria-label="Cuenta del gasto" style={{ maxWidth: 260 }}>
              <option value="">Cuenta del gasto…</option>{expenseAccounts.map((a) => <option key={a.code} value={a.code}>{a.code} · {a.name}</option>)}</select>
          // Sin permiso para ver el plan de cuentas se escribe el código.
          : <input placeholder="Cuenta (p. ej. 636)" value={f.accountCode} onChange={(e) => setF({ ...f, accountCode: e.target.value })} required style={{ width: 130 }} />}
        <input placeholder="Descripción" value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} maxLength={200} required />
        <input inputMode="decimal" placeholder={credit ? 'Importe sin IGV' : 'Total'} value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value })} required style={{ width: 130 }} />
        {credit && <label><input type="checkbox" checked={f.taxed} onChange={(e) => setF({ ...f, taxed: e.target.checked })} /> Gravado con IGV</label>}
        {f.docTypeCode === '02' && <label><input type="checkbox" checked={f.withholdingSuspended} onChange={(e) => setF({ ...f, withholdingSuspended: e.target.checked })} /> Tiene suspensión de retención</label>}
        {f.docTypeCode === '01' && <DetractionSelect value={f.detractionCode} onChange={(detractionCode) => setF({ ...f, detractionCode })} />}
        {f.docTypeCode === '01' && f.detractionCode === '027' && <input inputMode="decimal" placeholder="Valor referencial del servicio" value={f.referenceValue} onChange={(e) => setF({ ...f, referenceValue: e.target.value })} />}
        <button>Registrar gasto</button>
      </form>}
      <table><thead><tr><th>Número</th><th>Tipo</th><th>Proveedor</th><th>Cuenta</th><th>Total</th><th>Retención</th><th /></tr></thead>
        <tbody>{list.data.map((x) => <tr key={x.id}><td>{x.number}</td><td>{TYPES[x.docTypeCode]}</td><td>{x.partnerName}</td><td>{x.accountCode}</td><td>{fmt(x.total)}</td><td>{x.withholding ? fmt(x.withholding) : '—'}</td>
          <td>{x.isReversed ? 'Anulado' : can(PurPerms.Reverse) && <button onClick={() => void list.act(() => api.request(`/api/purchasing/expenses/${x.id}/reverse`, { method: 'POST', body: { reason: 'Anulado desde compras' } }))}>Anular</button>}</td></tr>)}</tbody></table>
    </div>
  )
}
