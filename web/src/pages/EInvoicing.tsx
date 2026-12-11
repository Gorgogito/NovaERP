import { useEffect, useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { EInvPerms, EDOC_STATUS, BATCH_STATUS, DOC_NAME, type BatchInfo, type ElectronicDoc, type IssuerDto } from '../api/types'
import { todayPe } from '../dates'

const save = (blob: Blob, name: string) => {
  const url = URL.createObjectURL(blob); const a = document.createElement('a')
  a.href = url; a.download = name; a.click(); URL.revokeObjectURL(url)
}

export default function EInvoicing() {
  const { can, api } = useSession()
  const [filter, setFilter] = useState('')
  const docs = useLoad<ElectronicDoc>(`/api/einvoicing/documents?take=100${filter ? `&status=${filter}` : ''}`)
  const batches = useLoad<BatchInfo>('/api/einvoicing/batches?take=50')
  const [day, setDay] = useState(() => todayPe())
  const [issuer, setIssuer] = useState<IssuerDto>({ ruc: '', legalName: '', tradeName: '', address: '', detractionAccount: '' })
  const [issuerSaved, setIssuerSaved] = useState<boolean | null>(null)
  const [err, setErr] = useState<string | null>(null)
  const [msg, setMsg] = useState<string | null>(null)
  const [excluding, setExcluding] = useState<ElectronicDoc | null>(null)
  const [reason, setReason] = useState('')

  useEffect(() => {
    api.request<IssuerDto | undefined>('/api/einvoicing/issuer')
      .then((i) => { if (i) setIssuer({ ...i, tradeName: i.tradeName ?? '', address: i.address ?? '', detractionAccount: i.detractionAccount ?? '' }); setIssuerSaved(!!i) })
      .catch((e) => setErr(e instanceof Error ? e.message : 'Error'))
  }, [api])

  const wrap = async (fn: () => Promise<unknown>) => { setErr(null); setMsg(null); try { await fn() } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  const saveIssuer = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    await api.request('/api/einvoicing/issuer', { method: 'PUT', body: { ...issuer, tradeName: issuer.tradeName || null, address: issuer.address || null, detractionAccount: issuer.detractionAccount || null } })
    setIssuerSaved(true); setMsg('Datos del emisor guardados.')
  }) }
  const send = (id: string) => wrap(async () => { await api.request(`/api/einvoicing/documents/${id}/send`, { method: 'POST' }); await docs.load() })
  const sendAll = () => wrap(async () => { const r = await api.request<ElectronicDoc[]>('/api/einvoicing/documents/send-pending', { method: 'POST' }); setMsg(`Se procesaron ${r.length} comprobantes.`); await docs.load() })
  const summarize = () => wrap(async () => {
    await api.request('/api/einvoicing/summaries', { method: 'POST', body: { date: day } })
    await Promise.all([batches.load(), docs.load()])
  })
  const process = (id: string) => wrap(async () => { await api.request(`/api/einvoicing/batches/${id}/process`, { method: 'POST' }); await Promise.all([batches.load(), docs.load()]) })
  const downloadBatch = (b: BatchInfo, what: 'xml' | 'cdr') => wrap(async () => {
    const blob = await api.download(`/api/einvoicing/batches/${b.id}/${what}`)
    if (!blob) { setMsg('Todavía no hay constancia de recepción.'); return }
    save(blob, `${b.code}.${what === 'xml' ? 'xml' : 'zip'}`)
  })
  const exclude = (e: FormEvent) => { e.preventDefault(); if (!excluding) return; void wrap(async () => {
    await api.request(`/api/einvoicing/documents/${excluding.id}/exclude`, { method: 'POST', body: { reason } })
    setExcluding(null); setReason(''); await docs.load()
    setMsg(`${excluding.number} quedó como rechazada: ábrala en «Ventas» para reemitirla o revertir sus efectos.`)
  }) }
  const download = (d: ElectronicDoc, what: 'xml' | 'cdr') => wrap(async () => {
    const blob = await api.download(`/api/einvoicing/documents/${d.id}/${what}`)
    if (!blob) { setMsg(what === 'cdr' ? 'Todavía no hay constancia de recepción.' : 'No hay archivo.'); return }
    save(blob, `${d.docTypeCode}-${d.number}.${what === 'xml' ? 'xml' : 'zip'}`)
  })

  return (
    <section>
      <h2>Facturación electrónica</h2><Err msg={err ?? docs.err} />
      {msg && <p role="status">{msg}</p>}
      <p><small>Ambiente de pruebas: los envíos van a un emulador del OSE (SIMULACION). No son comprobantes válidos ante SUNAT.</small></p>

      <h3>Datos del emisor {issuerSaved === false && <small style={{ color: '#b00020' }}>— faltan: sin ellos no se puede facturar</small>}</h3>
      <form onSubmit={saveIssuer} style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
        <input placeholder="RUC" value={issuer.ruc} onChange={(e) => setIssuer({ ...issuer, ruc: e.target.value })} maxLength={11} required disabled={!can(EInvPerms.Setup)} />
        <input placeholder="Razón social" value={issuer.legalName} onChange={(e) => setIssuer({ ...issuer, legalName: e.target.value })} required disabled={!can(EInvPerms.Setup)} />
        <input placeholder="Nombre comercial" value={issuer.tradeName ?? ''} onChange={(e) => setIssuer({ ...issuer, tradeName: e.target.value })} disabled={!can(EInvPerms.Setup)} />
        <input placeholder="Domicilio fiscal" value={issuer.address ?? ''} onChange={(e) => setIssuer({ ...issuer, address: e.target.value })} disabled={!can(EInvPerms.Setup)} style={{ flex: 1 }} />
        <input placeholder="Cuenta de detracciones (Banco de la Nación)" value={issuer.detractionAccount ?? ''} onChange={(e) => setIssuer({ ...issuer, detractionAccount: e.target.value })} maxLength={20} disabled={!can(EInvPerms.Setup)} style={{ width: 280 }} />
        {can(EInvPerms.Setup) && <button>Guardar</button>}
      </form>

      <h3>Comprobantes</h3>
      <div style={{ display: 'flex', gap: 8, marginBottom: 8 }}>
        <select value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="Filtrar por estado">
          <option value="">Todos</option>{Object.entries(EDOC_STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
        {can(EInvPerms.Send) && <button onClick={() => void sendAll()}>Enviar pendientes</button>}
      </div>
      <table><thead><tr><th>Tipo</th><th>Número</th><th>Estado</th><th>Respuesta</th><th>Intentos</th><th /></tr></thead>
        <tbody>{docs.data.map((d) => <tr key={d.id}>
          <td>{DOC_NAME[d.docTypeCode]}</td><td>{d.number}</td><td>{d.voidedAt ? 'Anulado' : d.voidPending ? 'Anulación en curso' : EDOC_STATUS[d.status] ?? d.status}</td>
          <td>{d.responseCode ? `${d.responseCode}: ${d.responseDescription ?? ''}` : d.lastError ?? ''}</td><td>{d.attempts}</td>
          <td style={{ display: 'flex', gap: 4 }}>
            {can(EInvPerms.Send) && d.delivery === 'direct' && (d.status === 'pending' || d.status === 'send_error') && <button onClick={() => void send(d.id)}>Enviar</button>}
            {can(EInvPerms.Send) && d.delivery === 'summary' && d.status === 'pending' && d.lastError?.startsWith('El envío fue rechazado') &&
              <button onClick={() => { setExcluding(d); setReason('') }}>Excluir del resumen</button>}
            <button onClick={() => void download(d, 'xml')}>XML</button>
            {d.status !== 'pending' && d.status !== 'send_error' && <button onClick={() => void download(d, 'cdr')}>CDR</button>}
          </td></tr>)}</tbody></table>
      {excluding && <form onSubmit={exclude} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginTop: 8 }}>
        <small style={{ flexBasis: '100%' }}>Use esto solo si {excluding.number} tiene un dato que hace rechazar el resumen. Quedará como rechazada y su número no se vuelve a usar.</small>
        <input placeholder={`Motivo para excluir ${excluding.number}`} value={reason} onChange={(e) => setReason(e.target.value)} minLength={3} maxLength={100} required style={{ flex: 1 }} />
        <button>Marcar como rechazada</button><button type="button" onClick={() => setExcluding(null)}>Cancelar</button></form>}
      <h3>Resúmenes diarios y bajas</h3>
      <p><small>Las boletas y sus notas se informan juntas, por fecha de emisión (RC). Las bajas de facturas se comunican aparte (RA) y las reversiones de retenciones y percepciones, en su resumen (RR).</small></p>
      {can(EInvPerms.Send) && <div style={{ display: 'flex', gap: 8, marginBottom: 8 }}>
        <input type="date" value={day} onChange={(e) => setDay(e.target.value)} aria-label="Fecha de emisión de las boletas" />
        <button onClick={() => void summarize()}>Generar y enviar resumen</button></div>}
      <Err msg={batches.err} />
      <table><thead><tr><th>Identificador</th><th>Fecha de emisión</th><th>Docs.</th><th>Estado</th><th>Respuesta</th><th /></tr></thead>
        <tbody>{batches.data.map((b) => <tr key={b.id}>
          <td>{b.code}</td><td>{b.referenceDate}</td><td>{b.documents}</td><td>{BATCH_STATUS[b.status] ?? b.status}</td>
          <td>{b.responseCode ? `${b.responseCode}: ${b.responseDescription ?? ''}` : b.lastError ?? ''}</td>
          <td style={{ display: 'flex', gap: 4 }}>
            {can(EInvPerms.Send) && ['pending', 'sent', 'send_error'].includes(b.status) && <button onClick={() => void process(b.id)}>{b.status === 'sent' ? 'Consultar' : 'Reintentar'}</button>}
            <button onClick={() => void downloadBatch(b, 'xml')}>XML</button>
            {(b.status === 'accepted' || b.status === 'rejected') && <button onClick={() => void downloadBatch(b, 'cdr')}>CDR</button>}
          </td></tr>)}</tbody></table>
      {docs.data.some((d) => d.status === 'rejected') && <p><small>Un comprobante rechazado no se reenvía ni admite notas: ábralo en «Ventas» para reemitirlo o revertir sus efectos.</small></p>}
    </section>
  )
}
