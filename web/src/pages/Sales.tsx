import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import Notes from './Notes'
import CollectNow from './CollectNow'
import { useSession } from '../session'
import { fmt } from '../money'
import { CurrencySelect, cur } from '../currency'
import { SalesPerms, TreasuryPerms, ORDER_STATUS, EDOC_STATUS, DOC_NAME, BATCH_STATUS, PERCEPTION_REGIMES, type BatchInfo, type InvoiceDto, type InvoiceSummary, type ItemDto, type OrderDto, type OrderSummary, type PartnerSummary, type SetupStatus, type WarehouseDto } from '../api/types'
import DetractionSelect from './DetractionSelect'
import DetractionDetails, { detractionExtra } from './DetractionDetails'
import { todayPe } from '../dates'

interface Line { itemId: string; warehouseId: string; quantity: string; unitPrice: string; discountPct: string }
const blank = (): Line => ({ itemId: '', warehouseId: '', quantity: '1', unitPrice: '', discountPct: '0' })
const today = () => todayPe()
const TYPE: Record<string, string> = { quotation: 'Cotización', order: 'Pedido' }
const AFFECTATION: Record<string, string> = { taxed: 'Gravado', exempt: 'Exonerado', unaffected: 'Inafecto' }

export default function Sales() {
  const { can, api } = useSession()
  const orders = useLoad<OrderSummary>('/api/sales/orders?take=100')
  const invoices = useLoad<InvoiceSummary>('/api/sales/invoices?take=50')
  const customers = useLoad<PartnerSummary>('/api/masterdata/partners?role=customer&take=200')
  const items = useLoad<ItemDto>('/api/masterdata/items?take=200')
  const whs = useLoad<WarehouseDto>('/api/inventory/warehouses')
  const [setup, setSetup] = useState<SetupStatus | null>(null)
  const [detail, setDetail] = useState<OrderDto | null>(null)
  const [invoice, setInvoice] = useState<InvoiceDto | null>(null)
  const [open, setOpen] = useState(false)
  const [docType, setDocType] = useState('order')
  const [partnerId, setPartnerId] = useState('')
  const [date, setDate] = useState(today)
  const [currency, setCurrency] = useState('PEN')
  const [notes, setNotes] = useState('')
  const [lines, setLines] = useState<Line[]>([blank()])
  const [series, setSeries] = useState('')
  const [err, setErr] = useState<string | null>(null)
  const [voiding, setVoiding] = useState<{ what: 'invoices' | 'notes'; id: string } | null>(null)
  const [voidReason, setVoidReason] = useState('')
  const [voidResult, setVoidResult] = useState<string | null>(null)
  const [voidError, setVoidError] = useState<string | null>(null)
  const [reissue, setReissue] = useState({ series: '', date: '' })

  const [detraction, setDetraction] = useState('')
  const [perception, setPerception] = useState('')
  const [advance, setAdvance] = useState({ amount: '', affectation: 'taxed' })
  const [extra, setExtra] = useState<Record<string, string>>({})
  const wrap = async (fn: () => Promise<unknown>) => { setErr(null); try { await fn() } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  const refresh = () => Promise.all([orders.load(), invoices.load()])
  const loadSetup = () => wrap(async () => setSetup(await api.request<SetupStatus>('/api/sales/setup')))
  const setLine = (i: number, p: Partial<Line>) => setLines(lines.map((l, k) => (k === i ? { ...l, ...p } : l)))
  const sellable = items.data.filter((x) => x.isActive && x.isSold)
  const kindOf = (id: string) => items.data.find((x) => x.id === id)?.kind

  const submit = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    const body = { docType, partnerId, issueDate: date, validUntil: null, currencyCode: currency, notes: notes.trim() || null, lines: lines.map((l) => ({
      itemId: l.itemId, warehouseId: kindOf(l.itemId) === 'inventory' ? l.warehouseId : null, quantity: Number(l.quantity),
      unitPrice: l.unitPrice.trim() === '' ? null : Number(l.unitPrice), discountPct: Number(l.discountPct) })) }
    await api.request('/api/sales/orders', { method: 'POST', body }); setOpen(false); setLines([blank()]); setNotes(''); await refresh()
  }) }
  const show = (id: string) => wrap(async () => { setInvoice(null); setSeries(''); setDetraction(''); setExtra({}); setAdvance({ amount: '', affectation: 'taxed' }); setDetail(await api.request<OrderDto>(`/api/sales/orders/${id}`)) })
  const action = (id: string, what: 'confirm' | 'convert' | 'cancel') => wrap(async () => {
    const r = await api.request<OrderDto>(`/api/sales/orders/${id}/${what}`, { method: 'POST' })
    setDetail(what === 'convert' ? null : r); await refresh()
  })
  const issue = (id: string) => wrap(async () => {
    const inv = await api.request<InvoiceDto>(`/api/sales/orders/${id}/invoice`, { method: 'POST', body: { seriesCode: series || defaultSeries(), issueDate: null, dueDate: perception ? todayPe() : null, perceptionRegime: perception || null,
      detractionCode: (series || defaultSeries()).startsWith('F') ? detraction || null : null,
      ...((series || defaultSeries()).startsWith('F') ? detractionExtra(detraction, extra) : {}) } })
    setDetail(null); setVoiding(null); setVoidResult(null); setInvoice(inv); await refresh()
  })
  // El anticipo no mueve stock; la factura final del pedido lo descuenta.
  const issueAdvance = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    if (!detail) return
    await api.request(`/api/sales/orders/${detail.id}/advance`, { method: 'POST', body: { seriesCode: series || defaultSeries(), amount: Number(advance.amount), affectation: advance.affectation } })
    await show(detail.id); await refresh()
  }) }
  const showInvoice = (id: string) => wrap(async () => { setDetail(null); setVoiding(null); setVoidResult(null); setReissue({ series: '', date: '' }); setInvoice(await api.request<InvoiceDto>(`/api/sales/invoices/${id}`)) })
  // Factura para clientes con RUC; boleta para el resto. El usuario puede cambiar la serie.
  const defaultSeries = () => (detail?.partnerDocType === '6' ? 'F001' : 'B001')
  const askVoid = (what: 'invoices' | 'notes', id: string) => { setVoiding({ what, id }); setVoidReason(''); setVoidResult(null); setVoidError(null) }
  const confirmVoid = async (e: FormEvent) => {
    e.preventDefault(); setVoidError(null)
    if (!voiding || !invoice) return
    try {
    const batch = await api.request<BatchInfo>(`/api/sales/${voiding.what}/${voiding.id}/void`, { method: 'POST', body: { reason: voidReason } })
    setVoiding(null)
    await showInvoice(invoice.id)
    setVoidResult(`Baja ${batch.code}: ${BATCH_STATUS[batch.status] ?? batch.status}${batch.lastError ? ` · ${batch.lastError}` : ''}`)
    await refresh()
    } catch (x) { setVoidError(x instanceof Error ? x.message : 'Error') }
  }
  // Un comprobante rechazado no vale ante SUNAT: se deshacen su asiento, su stock y su saldo.
  const revert = (what: 'invoices' | 'notes', id: string) => wrap(async () => {
    if (!invoice) return
    await api.request(`/api/sales/${what}/${id}/revert-rejected`, { method: 'POST' })
    await showInvoice(invoice.id); await refresh()
  })
  // La operación sí ocurrió: se emite otro número y el comprobante nuevo hereda la salida de stock, el saldo y los cobros.
  const reissueInvoice = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    if (!invoice) return
    const next = await api.request<InvoiceDto>(`/api/sales/invoices/${invoice.id}/reissue`, { method: 'POST', body: { seriesCode: reissue.series || null, issueDate: reissue.date || null } })
    await showInvoice(next.id); await refresh()
  }) }
  const reissueNote = (id: string) => wrap(async () => {
    if (!invoice) return
    await api.request(`/api/sales/notes/${id}/reissue`, { method: 'POST', body: {} })
    await showInvoice(invoice.id); await refresh()
  })
  const applyDefaults = () => wrap(async () => setSetup(await api.request<SetupStatus>('/api/sales/setup/apply-defaults', { method: 'POST' })))

  return (
    <section>
      <h2>Ventas</h2><Err msg={err ?? orders.err ?? invoices.err} />
      <div style={{ display: 'flex', gap: 8 }}>
        {can(SalesPerms.Manage) && !open && <button onClick={() => setOpen(true)}>Nuevo documento</button>}
        <button onClick={() => void loadSetup()}>Configuración</button>
      </div>
      {setup && <div style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0' }}>
        <strong>{setup.complete ? 'Configuración completa' : 'Falta configurar parámetros de ventas'}</strong>
        <table><thead><tr><th>Parámetro</th><th>Actual</th><th>Sugerido (sin validar por un contador)</th></tr></thead>
          <tbody>{setup.items.map((i) => <tr key={i.key}><td>{i.key}</td><td>{i.currentValue ?? '—'}</td><td>{i.suggestedValue}</td></tr>)}</tbody></table>
        {can(SalesPerms.Setup) && !setup.complete && <button onClick={() => void applyDefaults()}>Aplicar valores sugeridos</button>}
        <button onClick={() => setSetup(null)}>Cerrar</button>
      </div>}
      {open && <form onSubmit={submit} style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0', display: 'grid', gap: 8 }}>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <select value={docType} onChange={(e) => setDocType(e.target.value)}><option value="order">Pedido</option><option value="quotation">Cotización</option></select>
          <select value={partnerId} onChange={(e) => setPartnerId(e.target.value)} required><option value="">Cliente…</option>{customers.data.filter((p) => p.isActive).map((p) => <option key={p.id} value={p.id}>{p.legalName}</option>)}</select>
          <input type="date" value={date} onChange={(e) => setDate(e.target.value)} required />
          <CurrencySelect value={currency} onChange={(v) => { setCurrency(v); if (v !== 'PEN') setLines(lines.map((l) => ({ ...l, unitPrice: '' }))) }} />
          <input placeholder="Notas" value={notes} onChange={(e) => setNotes(e.target.value)} style={{ flex: 1 }} />
        </div>
        <table><thead><tr><th>Artículo</th><th>Almacén</th><th>Cantidad</th><th>Precio (sin IGV)</th><th>Desc. %</th><th /></tr></thead><tbody>
          {lines.map((l, i) => <tr key={i}>
            <td><select value={l.itemId} onChange={(e) => { const it = items.data.find((x) => x.id === e.target.value); setLine(i, { itemId: e.target.value, unitPrice: it && currency === 'PEN' ? String(it.listPrice) : '' }) }} required><option value="">—</option>{sellable.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></td>
            <td>{kindOf(l.itemId) === 'inventory' ? <select value={l.warehouseId} onChange={(e) => setLine(i, { warehouseId: e.target.value })} required><option value="">—</option>{whs.data.filter((w) => w.isActive).map((w) => <option key={w.id} value={w.id}>{w.code}</option>)}</select> : '—'}</td>
            <td><input inputMode="decimal" value={l.quantity} onChange={(e) => setLine(i, { quantity: e.target.value })} required /></td>
            <td><input inputMode="decimal" value={l.unitPrice} onChange={(e) => setLine(i, { unitPrice: e.target.value })} placeholder={currency === 'PEN' ? 'lista' : currency} required={currency !== 'PEN'} /></td>
            <td><input inputMode="decimal" value={l.discountPct} onChange={(e) => setLine(i, { discountPct: e.target.value })} /></td>
            <td>{lines.length > 1 && <button type="button" onClick={() => setLines(lines.filter((_, k) => k !== i))}>Quitar</button>}</td></tr>)}
        </tbody></table>
        <small>El IGV y los totales los calcula el servidor al guardar.</small>
        <div style={{ display: 'flex', gap: 8 }}><button type="button" onClick={() => setLines([...lines, blank()])}>Agregar línea</button><button>Guardar borrador</button><button type="button" onClick={() => setOpen(false)}>Cancelar</button></div>
      </form>}
      <h3>Cotizaciones y pedidos</h3>
      <table><thead><tr><th>Número</th><th>Tipo</th><th>Cliente</th><th>Fecha</th><th>Estado</th><th>Total</th><th /></tr></thead>
        <tbody>{orders.data.map((o) => <tr key={o.id}><td>{o.number}</td><td>{TYPE[o.docType]}</td><td>{o.partnerName}</td><td>{o.issueDate}</td><td>{ORDER_STATUS[o.status] ?? o.status}</td><td>{cur(o.currencyCode)}{fmt(o.total)}</td><td><button onClick={() => void show(o.id)}>Ver</button></td></tr>)}</tbody></table>
      {detail && <div style={{ border: '1px solid #888', padding: 12, marginTop: 12 }}>
        <h3>{detail.number} · {ORDER_STATUS[detail.status]}</h3>
        <p>{detail.partnerName} · {detail.issueDate}{detail.notes ? ` · ${detail.notes}` : ''}</p>
        <table><thead><tr><th>Artículo</th><th>Cantidad</th><th>Precio</th><th>Desc. %</th><th>Afectación</th><th>Importe</th></tr></thead>
          <tbody>{detail.lines.map((l) => <tr key={l.lineNo}><td>{l.itemCode} · {l.description}</td><td>{l.quantity}</td><td>{fmt(l.unitPrice)}</td><td>{l.discountPct}</td><td>{AFFECTATION[l.affectation] ?? l.affectation}</td><td>{fmt(l.netAmount)}</td></tr>)}</tbody></table>
        <p>Gravado {fmt(detail.taxable)} · Exonerado {fmt(detail.exempt)} · Inafecto {fmt(detail.unaffected)} · IGV {fmt(detail.igv)} · <strong>Total {cur(detail.currencyCode)}{fmt(detail.total)}</strong></p>
        {(detail.advances?.length ?? 0) > 0 && <table><thead><tr><th>Anticipo</th><th>Fecha</th><th>Total</th><th>Estado</th><th /></tr></thead>
          <tbody>{detail.advances!.map((a) => <tr key={a.id}><td>{a.number}</td><td>{a.issueDate}</td><td>{fmt(a.total)}</td><td>{a.reverted ? 'Sin efecto' : a.applied ? 'Descontado' : 'Por descontar'}</td>
            <td><button onClick={() => void showInvoice(a.id)}>Ver</button></td></tr>)}</tbody></table>}
        {detail.docType === 'order' && detail.status === 'confirmed' && can(SalesPerms.Invoice) && <form onSubmit={issueAdvance} style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap', margin: '8px 0' }}>
          <input inputMode="decimal" placeholder="Importe del anticipo (con IGV)" value={advance.amount} onChange={(e) => setAdvance({ ...advance, amount: e.target.value })} required />
          <select value={advance.affectation} onChange={(e) => setAdvance({ ...advance, affectation: e.target.value })} aria-label="Afectación del anticipo">{Object.entries(AFFECTATION).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
          <button>Facturar anticipo</button>
        </form>}
        {detail.status === 'pending_approval' && <p role="status">Esperando aprobación. Cuando se apruebe, vuelva a pulsar «Confirmar».</p>}
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          {detail.docType === 'quotation' && detail.status === 'draft' && can(SalesPerms.Manage) && <button onClick={() => void action(detail.id, 'convert')}>Convertir en pedido</button>}
          {detail.docType === 'order' && ['draft', 'pending_approval'].includes(detail.status) && can(SalesPerms.Confirm) && <button onClick={() => void action(detail.id, 'confirm')}>Confirmar</button>}
          {detail.status === 'confirmed' && can(SalesPerms.Invoice) && <><input value={series || defaultSeries()} onChange={(e) => setSeries(e.target.value.toUpperCase())} style={{ width: 70 }} title="Serie: F para factura, B para boleta" />{(series || defaultSeries()).startsWith('F') && <DetractionSelect value={detraction} onChange={setDetraction} />}<select value={perception} onChange={(e) => setPerception(e.target.value)} aria-label="Percepción del IGV"><option value="">Sin percepción</option>{Object.entries(PERCEPTION_REGIMES).map(([k, v]) => <option key={k} value={k}>Percepción al contado: {v.name}</option>)}</select><button onClick={() => void issue(detail.id)}>Emitir {(series || defaultSeries()).startsWith('B') ? 'boleta' : 'factura'}</button>{(series || defaultSeries()).startsWith('F') && <DetractionDetails code={detraction} values={extra} onChange={setExtra} />}</>}
          {!['invoiced', 'cancelled', 'converted'].includes(detail.status) && can(SalesPerms.Manage) && <button onClick={() => void action(detail.id, 'cancel')}>Cancelar</button>}
          {detail.invoiceId && <button onClick={() => void showInvoice(detail.invoiceId!)}>Ver comprobante</button>}
          <button onClick={() => setDetail(null)}>Cerrar</button></div>
      </div>}
      <h3>Facturas y boletas</h3>
      <table><thead><tr><th>Número</th><th>Tipo</th><th>Cliente</th><th>Fecha</th><th>Total</th><th /></tr></thead>
        <tbody>{invoices.data.map((i) => <tr key={i.id}><td>{i.number}</td><td>{DOC_NAME[i.docTypeCode]}</td><td>{i.partnerName}</td><td>{i.issueDate}</td><td>{cur(i.currencyCode)}{fmt(i.total)}</td><td><button onClick={() => void showInvoice(i.id)}>Ver</button></td></tr>)}</tbody></table>
      {invoice && <div style={{ border: '1px solid #888', padding: 12, marginTop: 12 }}>
        <h3>{DOC_NAME[invoice.docTypeCode]} {invoice.number}</h3>
        <p>{invoice.partnerName} · emitida {invoice.issueDate} · vence {invoice.dueDate} · pedido {invoice.orderNumber}</p>
        <p>Gravado {fmt(invoice.taxable)} · Exonerado {fmt(invoice.exempt)} · Inafecto {fmt(invoice.unaffected)} · IGV {fmt(invoice.igv)} · <strong>Total {cur(invoice.currencyCode)}{fmt(invoice.total)}</strong>{invoice.currencyCode && invoice.currencyCode !== 'PEN' ? ` · tipo de cambio ${invoice.exchangeRate}` : ''}</p>
        {invoice.isAdvance && <p role="status">Comprobante de anticipo: la factura final del pedido lo descuenta.</p>}
        {(invoice.advanceTotal ?? 0) > 0 && <p role="status">Descuenta anticipos por {fmt(invoice.advanceTotal!)}; los importes son el saldo.</p>}
        <p>Costo de ventas {fmt(invoice.costOfSales)} · Asiento {invoice.journalNumber ?? '—'} · Movimiento {invoice.inventoryNumber ?? '—'}</p>
        {invoice.electronic
          ? <p role="status">Comprobante electrónico: <strong>{invoice.electronic.voidedAt ? 'Anulado' : EDOC_STATUS[invoice.electronic.status] ?? invoice.electronic.status}</strong>
              {invoice.electronic.responseCode ? ` · ${invoice.electronic.responseCode}: ${invoice.electronic.responseDescription ?? ''}` : invoice.electronic.lastError ? ` · ${invoice.electronic.lastError}` : ''}
              {invoice.electronic.environment === 'SIMULACION' && <small> (ambiente de simulación, no válido ante SUNAT)</small>}
              {invoice.docTypeCode === '03' && invoice.electronic.status === 'pending' && <small> Las boletas se informan con el resumen diario (pestaña «Fact. electrónica»).</small>}</p>
          : <small>Sin comprobante electrónico.</small>}<br />
        {invoice.perceptionAmount > 0 && <p role="status">Percepción del IGV: {fmt(invoice.perceptionAmount)} · total a cobrar {fmt(invoice.total + invoice.perceptionAmount)}.</p>}
        {invoice.detractionCode && <p role="status">Sujeta a detracción (código {invoice.detractionCode}): {fmt(invoice.detractionAmount)} a depositar en la cuenta del Banco de la Nación.</p>}
        {invoice.electronic?.voidedAt && <p role="status"><strong>Comprobante anulado.</strong> La venta, la cuenta por cobrar y la salida de inventario se revirtieron.</p>}
        {invoice.replacesNumber && <p>Reemplaza a {invoice.replacesNumber}, rechazado · operación del {invoice.operationDate}</p>}
        {invoice.electronic?.status === 'rejected' && (invoice.replacedByNumber
          ? <p role="status"><strong>Rechazado y reemplazado</strong> por {invoice.replacedByNumber}.</p>
          : invoice.reverted
          ? <p role="status"><strong>Rechazado y revertido.</strong> El pedido {invoice.orderNumber} puede facturarse de nuevo (con otro número) o cancelarse.</p>
          : <div role="alert">
              <p>SUNAT/OSE rechazó el comprobante: no tiene validez. Corrija la causa y elija una salida.</p>
              {can(SalesPerms.Void) && can(SalesPerms.Invoice) && <form onSubmit={reissueInvoice} style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <input value={reissue.series} onChange={(e) => setReissue({ ...reissue, series: e.target.value.toUpperCase() })} placeholder={invoice.number.split('-')[0]} aria-label="Serie del reemplazo" style={{ width: 70 }} />
                <input type="date" value={reissue.date} onChange={(e) => setReissue({ ...reissue, date: e.target.value })} aria-label="Fecha del reemplazo" />
                <button>Reemitir</button>
                <small>Si la venta se hizo: nuevo número, mismas cantidades e importes; no mueve stock. Sin fecha, se usa la original si está en plazo (3 días) y, si no, la de hoy.</small>
              </form>}
              {can(SalesPerms.Void) && <p><button onClick={() => void revert('invoices', invoice.id)}>Revertir sus efectos</button>{' '}
                <small>Si la venta no se hizo o la mercadería volvió: repone el stock y el pedido queda por facturar.</small></p>}
            </div>)}
        {invoice.electronic?.voidPending && <p role="status">Anulación en curso: revísela en «Fact. electrónica».</p>}
        {voidResult && <p role="status">{voidResult}</p>}
        {can(TreasuryPerms.Collect) && !invoice.reverted && !invoice.electronic?.voidPending && invoice.electronic?.status !== 'rejected' &&
          <CollectNow key={`${invoice.id}-${invoice.notes?.length ?? 0}`} docTypeCode={invoice.docTypeCode} number={invoice.number} />}
        <Notes key={invoice.id} invoice={invoice} onIssued={() => Promise.all([showInvoice(invoice.id), refresh()])} onVoid={(id) => askVoid('notes', id)} onRevert={(id) => void revert('notes', id)} onReissue={(id) => void reissueNote(id)} />
        {can(SalesPerms.Void) && invoice.electronic?.status === 'accepted' && !invoice.electronic.voidedAt && !invoice.electronic.voidPending && !voiding &&
          <button onClick={() => askVoid('invoices', invoice.id)}>Anular comprobante</button>}
        {voiding && <Err msg={voidError} />}
        {voiding && <form onSubmit={(e) => void confirmVoid(e)} style={{ display: 'flex', gap: 8, margin: '8px 0' }}>
          <input placeholder="Motivo de la anulación" value={voidReason} onChange={(e) => setVoidReason(e.target.value)} minLength={3} maxLength={100} required style={{ flex: 1 }} />
          <small style={{ alignSelf: 'center' }}>La baja solo procede si no se entregó al cliente.</small>
          <button>Confirmar anulación</button><button type="button" onClick={() => setVoiding(null)}>Cancelar</button></form>}
        <button onClick={() => setInvoice(null)}>Cerrar</button>
      </div>}
    </section>
  )
}
