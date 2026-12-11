import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { todayPe } from '../dates'
import { CurrencySelect, cur } from '../currency'
import ImportForm from './ImportForm'
import SupplierNotes from './SupplierNotes'
import Expenses from './Expenses'
import { PurPerms, PURCHASE_STATUS, type ItemDto, type PartnerSummary, type PurchaseInvoiceSummary, type PurchaseOrderDto, type PurchaseOrderSummary, type SetupStatus, type WarehouseDto } from '../api/types'
import DetractionSelect from './DetractionSelect'

interface Line { itemId: string; warehouseId: string; quantity: string; unitPrice: string; discountPct: string }
const blank = (): Line => ({ itemId: '', warehouseId: '', quantity: '1', unitPrice: '', discountPct: '0' })
type Panel = 'receive' | 'bill' | null

export default function Purchasing() {
  const { can, api } = useSession()
  const orders = useLoad<PurchaseOrderSummary>('/api/purchasing/orders?take=100')
  const invoices = useLoad<PurchaseInvoiceSummary>('/api/purchasing/invoices?take=50')
  const suppliers = useLoad<PartnerSummary>('/api/masterdata/partners?role=supplier&take=200')
  const items = useLoad<ItemDto>('/api/masterdata/items?take=200')
  const whs = useLoad<WarehouseDto>('/api/inventory/warehouses')
  const [setup, setSetup] = useState<SetupStatus | null>(null)
  const [detail, setDetail] = useState<PurchaseOrderDto | null>(null)
  const [open, setOpen] = useState(false)
  const [editing, setEditing] = useState<string | null>(null)
  const [partnerId, setPartnerId] = useState('')
  const [expected, setExpected] = useState('')
  const [currency, setCurrency] = useState('PEN')
  const [lines, setLines] = useState<Line[]>([blank()])
  const [panel, setPanel] = useState<Panel>(null)
  const [qty, setQty] = useState<Record<number, string>>({})
  const [doc, setDoc] = useState({ type: '01', series: '', number: '', issueDate: '', dueDate: '', igv: '', detractionCode: '', referenceValue: '' })
  const [reference, setReference] = useState('')
  const [advance, setAdvance] = useState({ series: '', number: '', amount: '' })
  const [reversing, setReversing] = useState<{ what: 'receipts' | 'invoices' | 'imports'; id: string; label: string } | null>(null)
  const [reason, setReason] = useState('')
  const [notesOf, setNotesOf] = useState<string | null>(null)
  const [expenses, setExpenses] = useState(false)
  const [err, setErr] = useState<string | null>(null)
  const [actionErr, setActionErr] = useState<string | null>(null)

  const wrap = async (fn: () => Promise<unknown>) => { setErr(null); try { await fn() } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  const act = async (fn: () => Promise<unknown>) => { setActionErr(null); try { await fn() } catch (x) { setActionErr(x instanceof Error ? x.message : 'Error') } }
  const refresh = () => Promise.all([orders.load(), invoices.load()])
  const reset = () => { setPanel(null); setQty({}); setReversing(null); setActionErr(null); setNotesOf(null) }
  const show = (id: string) => wrap(async () => { reset(); setDetail(await api.request<PurchaseOrderDto>(`/api/purchasing/orders/${id}`)) })
  const reload = async (id: string) => { reset(); setDetail(await api.request<PurchaseOrderDto>(`/api/purchasing/orders/${id}`)); await refresh() }
  const setLine = (i: number, p: Partial<Line>) => setLines(lines.map((l, k) => (k === i ? { ...l, ...p } : l)))
  const purchasable = items.data.filter((x) => x.isActive && x.isPurchased)
  const kindOf = (id: string) => items.data.find((x) => x.id === id)?.kind

  const closeForm = () => { setOpen(false); setEditing(null); setPartnerId(''); setExpected(''); setCurrency('PEN'); setLines([blank()]) }
  // Editar una orden (borrador o pendiente de aprobación) la devuelve a borrador.
  const edit = (o: PurchaseOrderDto) => {
    setCurrency(o.currencyCode ?? 'PEN')
    reset(); setEditing(o.id); setPartnerId(o.partnerId); setExpected(o.expectedDate ?? ''); setOpen(true)
    setLines(o.lines.map((l) => ({ itemId: l.itemId, warehouseId: l.warehouseId ?? '', quantity: String(l.quantity), unitPrice: String(l.unitPrice), discountPct: String(l.discountPct) })))
  }
  const submit = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    const issueDate = editing && detail ? detail.issueDate : todayPe()
    const body = { partnerId, issueDate, expectedDate: expected || null, currencyCode: currency, notes: editing ? detail?.notes ?? null : null, lines: lines.map((l) => ({
      itemId: l.itemId, warehouseId: kindOf(l.itemId) === 'inventory' ? l.warehouseId : null, quantity: Number(l.quantity), unitPrice: Number(l.unitPrice), discountPct: Number(l.discountPct) })) }
    if (editing) { await api.request(`/api/purchasing/orders/${editing}`, { method: 'PUT', body }); const id = editing; closeForm(); await reload(id) }
    else { await api.request('/api/purchasing/orders', { method: 'POST', body }); closeForm(); await refresh() }
  }) }
  // El anticipo se registra con su comprobante; las facturas siguientes lo descuentan.
  const submitAdvance = (e: FormEvent) => { e.preventDefault(); if (!detail) return; void act(async () => {
    await api.request(`/api/purchasing/orders/${detail.id}/advances`, { method: 'POST', body: { series: advance.series, number: advance.number, issueDate: todayPe(), amount: Number(advance.amount) } })
    setAdvance({ series: '', number: '', amount: '' }); await reload(detail.id)
  }) }
  const simple = (id: string, what: 'confirm' | 'cancel' | 'close') => act(async () => { await api.request(`/api/purchasing/orders/${id}/${what}`, { method: 'POST' }); await reload(id) })

  const pendingOf = (l: PurchaseOrderDto['lines'][number]) => panel === 'receive'
    ? (l.kind === 'inventory' ? l.quantity - l.receivedQuantity : 0)
    : (l.kind === 'inventory' ? l.receivedQuantity : l.quantity) - l.billedQuantity
  const startPanel = (p: Panel) => { reset(); setPanel(p); setReference(''); setDoc({ type: '01', series: '', number: '', issueDate: todayPe(), dueDate: '', igv: '', detractionCode: '', referenceValue: '' }) }
  const submitPanel = (e: FormEvent) => { e.preventDefault(); if (!detail) return; void act(async () => {
    // Sin cambios en las cantidades se procesa todo lo pendiente.
    const chosen = Object.keys(qty).length === 0 ? null : detail.lines.filter((l) => pendingOf(l) > 0)
      .map((l) => ({ lineNo: l.lineNo, quantity: Number(qty[l.lineNo] ?? pendingOf(l)) })).filter((l) => l.quantity !== 0)
    if (panel === 'receive') await api.request(`/api/purchasing/orders/${detail.id}/receipts`, { method: 'POST', body: { date: null, reference: reference || null, lines: chosen } })
    else await api.request(`/api/purchasing/orders/${detail.id}/invoices`, { method: 'POST', body: {
      docTypeCode: doc.type, series: doc.series, number: doc.number, issueDate: doc.issueDate, dueDate: doc.dueDate || null, postingDate: null, igv: doc.igv.trim() === '' ? null : Number(doc.igv), detractionCode: doc.detractionCode || null, referenceValue: doc.detractionCode === '027' && doc.referenceValue.trim() !== '' ? Number(doc.referenceValue) : null, lines: chosen } })
    await reload(detail.id)
  }) }
  const submitReversal = (e: FormEvent) => { e.preventDefault(); if (!detail || !reversing) return; void act(async () => {
    await api.request(`/api/purchasing/${reversing.what}/${reversing.id}/reverse`, { method: 'POST', body: { reason } })
    await reload(detail.id)
  }) }

  const hasStockPending = detail?.lines.some((l) => l.kind === 'inventory' && l.quantity > l.receivedQuantity)
  const hasBillable = detail?.lines.some((l) => (l.kind === 'inventory' ? l.receivedQuantity : l.quantity) > l.billedQuantity)
  const untouched = detail?.lines.every((l) => l.receivedQuantity === 0 && l.billedQuantity === 0)

  return (
    <section>
      <h2>Compras</h2><Err msg={err ?? orders.err ?? invoices.err} />
      <button onClick={() => setExpenses(!expenses)} aria-expanded={expenses}>Gastos sin orden de compra</button>
      {expenses && <Expenses suppliers={suppliers.data} />}
      <div style={{ display: 'flex', gap: 8 }}>
        {can(PurPerms.Manage) && !open && <button onClick={() => { closeForm(); setOpen(true) }}>Nueva orden de compra</button>}
        <button onClick={() => void wrap(async () => setSetup(await api.request<SetupStatus>('/api/purchasing/setup')))}>Configuración</button>
      </div>
      {setup && <div style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0' }}>
        <strong>{setup.complete ? 'Configuración completa' : 'Falta configurar parámetros de compras'}</strong>
        <table><thead><tr><th>Parámetro</th><th>Actual</th><th>Sugerido (sin validar por un contador)</th></tr></thead>
          <tbody>{setup.items.map((i) => <tr key={i.key}><td>{i.key}</td><td>{i.currentValue ?? '—'}</td><td>{i.suggestedValue}</td></tr>)}</tbody></table>
        {can(PurPerms.Setup) && !setup.complete && <button onClick={() => void wrap(async () => setSetup(await api.request<SetupStatus>('/api/purchasing/setup/apply-defaults', { method: 'POST' })))}>Aplicar valores sugeridos</button>}
        <button onClick={() => setSetup(null)}>Cerrar</button>
      </div>}
      {open && <form onSubmit={submit} style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0', display: 'grid', gap: 8 }}>
        <select value={partnerId} onChange={(e) => setPartnerId(e.target.value)} required aria-label="Proveedor"><option value="">Proveedor…</option>{suppliers.data.filter((p) => p.isActive).map((p) => <option key={p.id} value={p.id}>{p.legalName}</option>)}</select>
        <label>Entrega esperada <input type="date" value={expected} onChange={(e) => setExpected(e.target.value)} /></label>
          <CurrencySelect value={currency} onChange={setCurrency} />
        <table><thead><tr><th>Artículo</th><th>Almacén</th><th>Cantidad</th><th>Precio (sin IGV)</th><th>Desc. %</th><th /></tr></thead><tbody>
          {lines.map((l, i) => <tr key={i}>
            <td><select value={l.itemId} onChange={(e) => setLine(i, { itemId: e.target.value })} required><option value="">—</option>{purchasable.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></td>
            <td>{kindOf(l.itemId) === 'inventory' ? <select value={l.warehouseId} onChange={(e) => setLine(i, { warehouseId: e.target.value })} required><option value="">—</option>{whs.data.filter((w) => w.isActive).map((w) => <option key={w.id} value={w.id}>{w.code}</option>)}</select> : '—'}</td>
            <td><input inputMode="decimal" value={l.quantity} onChange={(e) => setLine(i, { quantity: e.target.value })} required /></td>
            <td><input inputMode="decimal" value={l.unitPrice} onChange={(e) => setLine(i, { unitPrice: e.target.value })} required /></td>
            <td><input inputMode="decimal" value={l.discountPct} onChange={(e) => setLine(i, { discountPct: e.target.value })} /></td>
            <td>{lines.length > 1 && <button type="button" onClick={() => setLines(lines.filter((_, k) => k !== i))}>Quitar</button>}</td></tr>)}
        </tbody></table>
        <div style={{ display: 'flex', gap: 8 }}><button type="button" onClick={() => setLines([...lines, blank()])}>Agregar línea</button><button>{editing ? 'Guardar cambios' : 'Guardar borrador'}</button><button type="button" onClick={closeForm}>Cancelar</button></div>
      </form>}

      <h3>Órdenes de compra</h3>
      <table><thead><tr><th>Número</th><th>Proveedor</th><th>Fecha</th><th>Estado</th><th>Total</th><th /></tr></thead>
        <tbody>{orders.data.map((o) => <tr key={o.id}><td>{o.number}</td><td>{o.partnerName}</td><td>{o.issueDate}</td><td>{PURCHASE_STATUS[o.status] ?? o.status}</td><td>{cur(o.currencyCode)}{fmt(o.total)}</td><td><button onClick={() => void show(o.id)}>Ver</button></td></tr>)}</tbody></table>

      {detail && <div style={{ border: '1px solid #888', padding: 12, marginTop: 12 }}>
        <h3>{detail.number} · {PURCHASE_STATUS[detail.status]}</h3>
        <p>{detail.partnerName} · {detail.issueDate}</p>
        <table><thead><tr><th>Artículo</th><th>Cantidad</th><th>Recibido</th><th>Facturado</th><th>Precio</th><th>Importe</th></tr></thead>
          <tbody>{detail.lines.map((l) => <tr key={l.lineNo}><td>{l.itemCode} · {l.description}</td><td>{l.quantity}</td><td>{l.kind === 'inventory' ? l.receivedQuantity : '—'}</td><td>{l.billedQuantity}</td><td>{fmt(l.unitPrice)}</td><td>{fmt(l.netAmount)}</td></tr>)}</tbody></table>
        <p>Gravado {fmt(detail.taxable)} · IGV {fmt(detail.igv)} · <strong>Total {cur(detail.currencyCode)}{fmt(detail.total)}</strong></p>
        {detail.status === 'pending_approval' && <p role="status">Esperando aprobación. Cuando se apruebe, vuelva a pulsar «Confirmar».</p>}
        {detail.receipts.length > 0 && <table><thead><tr><th>Recepción</th><th>Fecha</th><th>Guía</th><th>Importe</th><th>Asiento</th><th /></tr></thead>
          <tbody>{detail.receipts.map((r) => <tr key={r.id}><td>{r.number}</td><td>{r.date}</td><td>{r.reference ?? '—'}</td><td>{fmt(r.amount)}</td><td>{r.journalNumber}</td>
            <td>{r.isReversed ? 'Revertida' : can(PurPerms.Reverse) && <button onClick={() => { reset(); setReason(''); setReversing({ what: 'receipts', id: r.id, label: r.number }) }}>Revertir</button>}</td></tr>)}</tbody></table>}
        {detail.invoices.length > 0 && <table><thead><tr><th>Factura</th><th>Emisión</th><th>Vence</th><th>Total</th><th /></tr></thead>
          <tbody>{detail.invoices.map((i) => <tr key={i.id}><td>{i.number}{i.isAdvance && <small> · anticipo {i.applied ? 'descontado' : 'por descontar'}</small>}</td><td>{i.issueDate}</td><td>{i.dueDate}</td><td>{cur(detail.currencyCode)}{fmt(i.total)}</td>
            <td>{i.isReversed ? 'Anulada' : <>{!i.isAdvance && <button onClick={() => setNotesOf(i.id)}>Notas</button>}{can(PurPerms.Reverse) && <button onClick={() => { reset(); setReason(''); setReversing({ what: 'invoices', id: i.id, label: i.number }) }}>Anular</button>}</>}</td></tr>)}</tbody></table>}

        {(detail.imports?.length ?? 0) > 0 && <table><thead><tr><th>DAM</th><th>Fecha</th><th>Costo en almacén</th><th>Tributos</th><th /></tr></thead>
          <tbody>{detail.imports!.map((m) => <tr key={m.id}><td>{m.number}</td><td>{m.date}</td><td>{fmt(m.landedCost)}</td><td>{fmt(m.taxesPayable)}</td>
            <td>{m.isReversed ? 'Anulada' : can(PurPerms.Reverse) && <button onClick={() => { reset(); setReason(''); setReversing({ what: 'imports', id: m.id, label: m.number }) }}>Anular</button>}</td></tr>)}</tbody></table>}
        {detail.status === 'confirmed' && (detail.currencyCode ?? 'PEN') !== 'PEN' && hasStockPending && can(PurPerms.Bill) &&
          <ImportForm key={detail.id} orderId={detail.id} currency={detail.currencyCode!} suppliers={suppliers.data.filter((s) => s.isActive)} onDone={() => reload(detail.id)} />}
        <Err msg={actionErr} />
        {reversing && <form onSubmit={submitReversal} style={{ display: 'flex', gap: 8, margin: '8px 0' }}>
          <input placeholder={`Motivo (${reversing.label})`} value={reason} onChange={(e) => setReason(e.target.value)} minLength={3} maxLength={200} required style={{ flex: 1 }} />
          <button>Confirmar</button><button type="button" onClick={() => setReversing(null)}>Cancelar</button></form>}
        {panel && <form onSubmit={submitPanel} style={{ border: '1px solid #ccc', padding: 12, display: 'grid', gap: 8 }}>
          <strong>{panel === 'receive' ? 'Recepción de mercadería' : 'Factura del proveedor'}</strong>
          {panel === 'receive'
            ? <input placeholder="Guía de remisión (opcional)" value={reference} onChange={(e) => setReference(e.target.value)} maxLength={50} />
            : <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
              <select value={doc.type} onChange={(e) => setDoc({ ...doc, type: e.target.value })} aria-label="Tipo"><option value="01">Factura</option><option value="14">Recibo de servicios</option></select>
              <input placeholder="Serie" value={doc.series} onChange={(e) => setDoc({ ...doc, series: e.target.value.toUpperCase() })} maxLength={4} required style={{ width: 70 }} />
              <input placeholder="Número" value={doc.number} onChange={(e) => setDoc({ ...doc, number: e.target.value })} maxLength={8} required />
              <label>Emisión <input type="date" value={doc.issueDate} onChange={(e) => setDoc({ ...doc, issueDate: e.target.value })} required /></label>
              <label>Vencimiento <input type="date" value={doc.dueDate} min={doc.issueDate} onChange={(e) => setDoc({ ...doc, dueDate: e.target.value })} title="Vacío: según el plazo del proveedor" /></label>
              <input placeholder="IGV del comprobante (opcional)" inputMode="decimal" value={doc.igv} onChange={(e) => setDoc({ ...doc, igv: e.target.value })} />
              <DetractionSelect value={doc.detractionCode} onChange={(detractionCode) => setDoc({ ...doc, detractionCode })} />
              {doc.detractionCode === '027' && <input inputMode="decimal" placeholder="Valor referencial del servicio" value={doc.referenceValue} onChange={(e) => setDoc({ ...doc, referenceValue: e.target.value })} />}
            </div>}
          <table><thead><tr><th>Artículo</th><th>Pendiente</th><th>Cantidad</th></tr></thead>
            <tbody>{detail.lines.filter((l) => pendingOf(l) > 0).map((l) => <tr key={l.lineNo}><td>{l.itemCode} · {l.description}</td><td>{pendingOf(l)}</td>
              <td><input inputMode="decimal" value={qty[l.lineNo] ?? String(pendingOf(l))} onChange={(e) => setQty({ ...qty, [l.lineNo]: e.target.value })} aria-label={`Cantidad línea ${l.lineNo}`} /></td></tr>)}</tbody></table>
          <div style={{ display: 'flex', gap: 8 }}><button>Registrar</button><button type="button" onClick={() => setPanel(null)}>Cancelar</button></div>
        </form>}

        {detail.status === 'confirmed' && can(PurPerms.Bill) && <form onSubmit={submitAdvance} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', margin: '8px 0' }}>
          <input placeholder="Serie del anticipo" value={advance.series} onChange={(e) => setAdvance({ ...advance, series: e.target.value.toUpperCase() })} maxLength={4} required style={{ width: 110 }} />
          <input placeholder="Número del anticipo" value={advance.number} onChange={(e) => setAdvance({ ...advance, number: e.target.value })} maxLength={8} required />
          <input inputMode="decimal" placeholder="Total del anticipo (con IGV)" value={advance.amount} onChange={(e) => setAdvance({ ...advance, amount: e.target.value })} required />
          <button>Registrar anticipo</button>
        </form>}
        <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
          {['draft', 'pending_approval'].includes(detail.status) && can(PurPerms.Manage) && !open && <button onClick={() => edit(detail)}>Editar</button>}
          {['draft', 'pending_approval'].includes(detail.status) && can(PurPerms.Confirm) && <button onClick={() => void simple(detail.id, 'confirm')}>Confirmar</button>}
          {detail.status === 'confirmed' && hasStockPending && can(PurPerms.Receive) && <button onClick={() => startPanel('receive')}>Recibir mercadería</button>}
          {detail.status === 'confirmed' && hasBillable && can(PurPerms.Bill) && <button onClick={() => startPanel('bill')}>Registrar factura</button>}
          {!['closed', 'cancelled'].includes(detail.status) && untouched && can(PurPerms.Manage) && <button onClick={() => void simple(detail.id, 'cancel')}>Cancelar orden</button>}
          {detail.status === 'confirmed' && !untouched && can(PurPerms.Manage) && <button onClick={() => void simple(detail.id, 'close')}>Cerrar orden</button>}
          <button onClick={() => setDetail(null)}>Cerrar vista</button>
        </div>
      </div>}

      <h3>Facturas de proveedores</h3>
      <table><thead><tr><th>Número</th><th>Proveedor</th><th>Emisión</th><th>Vence</th><th>Total</th><th>Estado</th><th /></tr></thead>
        <tbody>{invoices.data.map((i) => <tr key={i.id}><td>{i.number}</td><td>{i.partnerName}</td><td>{i.issueDate}</td><td>{i.dueDate}</td><td>{cur(i.currencyCode)}{fmt(i.total)}</td><td>{i.isReversed ? 'Anulada' : 'Registrada'}</td>
          <td>{!i.isReversed && <button onClick={() => setNotesOf(i.id)}>Notas</button>}</td></tr>)}</tbody></table>
      {notesOf && <SupplierNotes key={notesOf} invoiceId={notesOf} onChange={refresh} onClose={() => setNotesOf(null)} />}
    </section>
  )
}
