import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { InvPerms, MOVEMENT_KINDS, type ItemDto, type MovementDto, type MovementSummary, type WarehouseDto } from '../api/types'
import { todayPe } from '../dates'

interface Line { itemId: string; warehouseId: string; toWarehouseId: string; quantity: string; unitCost: string }
const blank = (): Line => ({ itemId: '', warehouseId: '', toWarehouseId: '', quantity: '', unitCost: '' })
const label = (k: string) => MOVEMENT_KINDS.find(([v]) => v === k)?.[1] ?? k

export default function Movements() {
  const { can, api } = useSession()
  const list = useLoad<MovementSummary>('/api/inventory/movements?take=50')
  const items = useLoad<ItemDto>('/api/masterdata/items?kind=inventory&take=200')
  const whs = useLoad<WarehouseDto>('/api/inventory/warehouses')
  const [detail, setDetail] = useState<MovementDto | null>(null)
  const [open, setOpen] = useState(false)
  const [kind, setKind] = useState('receipt')
  const [date, setDate] = useState(() => todayPe())
  const [reason, setReason] = useState('')
  const [lines, setLines] = useState<Line[]>([blank()])
  const [err, setErr] = useState<string | null>(null)

  const needsCost = kind === 'receipt' || kind === 'adjustment_in'
  const isTransfer = kind === 'transfer'
  const setLine = (i: number, p: Partial<Line>) => setLines(lines.map((l, k) => (k === i ? { ...l, ...p } : l)))
  const activeWhs = whs.data.filter((w) => w.isActive)

  async function submit(e: FormEvent) {
    e.preventDefault(); setErr(null)
    const body = { kind, date, reason: reason.trim() || null, reference: null, lines: lines.map((l) => ({
      itemId: l.itemId, warehouseId: l.warehouseId, quantity: Number(l.quantity),
      unitCost: needsCost ? Number(l.unitCost) : null, toWarehouseId: isTransfer ? l.toWarehouseId : null })) }
    try { await api.request('/api/inventory/movements', { method: 'POST', body }); setOpen(false); setLines([blank()]); setReason(''); await list.load() }
    catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }
  async function show(id: string) { setErr(null); try { setDetail(await api.request<MovementDto>(`/api/inventory/movements/${id}`)) } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  async function reverse(id: string) {
    const why = window.prompt('Motivo de la reversa (opcional):') ?? ''
    try { await api.request(`/api/inventory/movements/${id}/reverse`, { method: 'POST', body: { date: null, reason: why } }); setDetail(null); await list.load() }
    catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }

  return (
    <section>
      <h2>Movimientos de inventario</h2><Err msg={err ?? list.err} />
      {can(InvPerms.Post) && !open && <button onClick={() => setOpen(true)}>Nuevo movimiento</button>}
      {open && <form onSubmit={submit} style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0', display: 'grid', gap: 8 }}>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <select value={kind} onChange={(e) => setKind(e.target.value)}>{MOVEMENT_KINDS.filter(([v]) => v !== 'reversal').map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select>
          <input type="date" value={date} onChange={(e) => setDate(e.target.value)} required />
          <input placeholder={kind.startsWith('adjustment') ? 'Motivo (obligatorio)' : 'Motivo'} value={reason} onChange={(e) => setReason(e.target.value)} required={kind.startsWith('adjustment')} style={{ flex: 1 }} />
        </div>
        <table><thead><tr><th>Artículo</th><th>{isTransfer ? 'Origen' : 'Almacén'}</th>{isTransfer && <th>Destino</th>}<th>Cantidad</th>{needsCost && <th>Costo unit.</th>}<th /></tr></thead><tbody>
          {lines.map((l, i) => <tr key={i}>
            <td><select value={l.itemId} onChange={(e) => setLine(i, { itemId: e.target.value })} required><option value="">—</option>{items.data.filter((x) => x.isActive).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></td>
            <td><select value={l.warehouseId} onChange={(e) => setLine(i, { warehouseId: e.target.value })} required><option value="">—</option>{activeWhs.map((w) => <option key={w.id} value={w.id}>{w.code}</option>)}</select></td>
            {isTransfer && <td><select value={l.toWarehouseId} onChange={(e) => setLine(i, { toWarehouseId: e.target.value })} required><option value="">—</option>{activeWhs.filter((w) => w.id !== l.warehouseId).map((w) => <option key={w.id} value={w.id}>{w.code}</option>)}</select></td>}
            <td><input inputMode="decimal" value={l.quantity} onChange={(e) => setLine(i, { quantity: e.target.value })} required /></td>
            {needsCost && <td><input inputMode="decimal" value={l.unitCost} onChange={(e) => setLine(i, { unitCost: e.target.value })} required /></td>}
            <td>{lines.length > 1 && <button type="button" onClick={() => setLines(lines.filter((_, k) => k !== i))}>Quitar</button>}</td></tr>)}
        </tbody></table>
        {!needsCost && <small>Las salidas y traslados se valoran automáticamente al costo promedio.</small>}
        <div style={{ display: 'flex', gap: 8 }}><button type="button" onClick={() => setLines([...lines, blank()])}>Agregar línea</button><button>Registrar</button><button type="button" onClick={() => setOpen(false)}>Cancelar</button></div>
      </form>}
      <table><thead><tr><th>Número</th><th>Fecha</th><th>Tipo</th><th>Motivo</th><th /></tr></thead>
        <tbody>{list.data.map((m) => <tr key={m.id}><td>{m.number}{m.isReversed ? ' (revertido)' : ''}</td><td>{m.date}</td><td>{label(m.kind)}</td><td>{m.reason ?? ''}</td><td><button onClick={() => void show(m.id)}>Ver</button></td></tr>)}</tbody></table>
      {detail && <div style={{ border: '1px solid #888', padding: 12, marginTop: 12 }}>
        <h3>{detail.number} · {label(detail.kind)} · {detail.date}</h3>
        <table><thead><tr><th>Artículo</th><th>Almacén</th><th>Cantidad</th><th>Costo unit.</th><th>Valor</th></tr></thead>
          <tbody>{detail.lines.map((l) => <tr key={l.lineNo}><td>{l.itemCode} · {l.itemName}</td><td>{l.warehouseCode}</td><td>{l.quantityDelta}</td><td>{l.unitCost}</td><td>{fmt(l.valueDelta)}</td></tr>)}</tbody></table>
        <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
          {can(InvPerms.Post) && !detail.isReversed && detail.kind !== 'reversal' && <button onClick={() => void reverse(detail.id)}>Revertir</button>}
          <button onClick={() => setDetail(null)}>Cerrar</button></div>
      </div>}
    </section>
  )
}
