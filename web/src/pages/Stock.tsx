import { useState } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import type { KardexDto, StockRow } from '../api/types'
import { todayPe } from '../dates'

const q4 = (n: number) => n.toLocaleString('es-PE', { maximumFractionDigits: 4 })

export default function Stock() {
  const { api } = useSession()
  const stock = useLoad<StockRow>('/api/inventory/stock')
  const [kardex, setKardex] = useState<KardexDto | null>(null)
  const [from, setFrom] = useState(`${new Date().getFullYear()}-01-01`)
  const [to, setTo] = useState(() => todayPe())
  const [sel, setSel] = useState<StockRow | null>(null)
  const [err, setErr] = useState<string | null>(null)

  async function open(row: StockRow, f = from, t = to) {
    setSel(row); setErr(null)
    try { setKardex(await api.request<KardexDto>(`/api/inventory/kardex?itemId=${row.itemId}&warehouseId=${row.warehouseId}&from=${f}&to=${t}`)) }
    catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }
  const totalValue = stock.data.reduce((s, r) => s + r.value, 0)

  return (
    <section>
      <h2>Existencias</h2><Err msg={err ?? stock.err} />
      <p>Valor total del inventario (costo promedio): <strong>{fmt(totalValue)}</strong></p>
      <table><thead><tr><th>Almacén</th><th>Artículo</th><th>Cantidad</th><th>Costo prom.</th><th>Valor</th><th /></tr></thead>
        <tbody>{stock.data.map((r) => <tr key={r.itemId + r.warehouseId}><td>{r.warehouseCode}</td><td>{r.itemCode} · {r.itemName}</td><td>{q4(r.quantity)}</td><td>{r.averageCost.toLocaleString('es-PE', { minimumFractionDigits: 2, maximumFractionDigits: 6 })}</td><td>{fmt(r.value)}</td>
          <td><button onClick={() => void open(r)}>Kardex</button></td></tr>)}</tbody></table>
      {kardex && sel && <div style={{ border: '1px solid #888', padding: 12, marginTop: 12 }}>
        <h3>Kardex · {kardex.itemCode} {kardex.itemName} · {kardex.warehouseCode}</h3>
        <div style={{ display: 'flex', gap: 8, marginBottom: 8 }}>
          <label>Desde <input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></label>
          <label>Hasta <input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></label>
          <button onClick={() => void open(sel, from, to)}>Actualizar</button></div>
        <p>Saldo inicial: {q4(kardex.openingQuantity)} u · {fmt(kardex.openingValue)}</p>
        <table><thead><tr><th>Fecha</th><th>Movimiento</th><th>Entrada</th><th>Salida</th><th>Costo unit.</th><th>Valor</th><th>Saldo cant.</th><th>Saldo valor</th></tr></thead>
          <tbody>{kardex.rows.map((r, i) => <tr key={i}><td>{r.date}</td><td>{r.number}</td><td>{r.quantityIn ? q4(r.quantityIn) : ''}</td><td>{r.quantityOut ? q4(r.quantityOut) : ''}</td><td>{r.unitCost.toLocaleString('es-PE', { minimumFractionDigits: 2, maximumFractionDigits: 6 })}</td><td>{fmt(r.valueDelta)}</td><td>{q4(r.balanceQuantity)}</td><td>{fmt(r.balanceValue)}</td></tr>)}</tbody></table>
        <p>Saldo final: <strong>{q4(kardex.closingQuantity)} u · {fmt(kardex.closingValue)}</strong></p>
        <button onClick={() => { setKardex(null); setSel(null) }}>Cerrar</button>
      </div>}
    </section>
  )
}
