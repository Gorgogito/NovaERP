import { useEffect, useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { EInvPerms, EDOC_STATUS, type ElectronicDoc, type IssuerDto } from '../api/types'

const save = (blob: Blob, name: string) => {
  const url = URL.createObjectURL(blob); const a = document.createElement('a')
  a.href = url; a.download = name; a.click(); URL.revokeObjectURL(url)
}

export default function EInvoicing() {
  const { can, api } = useSession()
  const [filter, setFilter] = useState('')
  const docs = useLoad<ElectronicDoc>(`/api/einvoicing/documents?take=100${filter ? `&status=${filter}` : ''}`)
  const [issuer, setIssuer] = useState<IssuerDto>({ ruc: '', legalName: '', tradeName: '', address: '' })
  const [issuerSaved, setIssuerSaved] = useState<boolean | null>(null)
  const [err, setErr] = useState<string | null>(null)
  const [msg, setMsg] = useState<string | null>(null)

  useEffect(() => {
    api.request<IssuerDto | undefined>('/api/einvoicing/issuer')
      .then((i) => { if (i) setIssuer({ ...i, tradeName: i.tradeName ?? '', address: i.address ?? '' }); setIssuerSaved(!!i) })
      .catch((e) => setErr(e instanceof Error ? e.message : 'Error'))
  }, [api])

  const wrap = async (fn: () => Promise<unknown>) => { setErr(null); setMsg(null); try { await fn() } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  const saveIssuer = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    await api.request('/api/einvoicing/issuer', { method: 'PUT', body: { ...issuer, tradeName: issuer.tradeName || null, address: issuer.address || null } })
    setIssuerSaved(true); setMsg('Datos del emisor guardados.')
  }) }
  const send = (id: string) => wrap(async () => { await api.request(`/api/einvoicing/documents/${id}/send`, { method: 'POST' }); await docs.load() })
  const sendAll = () => wrap(async () => { const r = await api.request<ElectronicDoc[]>('/api/einvoicing/documents/send-pending', { method: 'POST' }); setMsg(`Se procesaron ${r.length} comprobantes.`); await docs.load() })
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
        {can(EInvPerms.Setup) && <button>Guardar</button>}
      </form>

      <h3>Comprobantes</h3>
      <div style={{ display: 'flex', gap: 8, marginBottom: 8 }}>
        <select value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="Filtrar por estado">
          <option value="">Todos</option>{Object.entries(EDOC_STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
        {can(EInvPerms.Send) && <button onClick={() => void sendAll()}>Enviar pendientes</button>}
      </div>
      <table><thead><tr><th>Número</th><th>Estado</th><th>Respuesta</th><th>Intentos</th><th /></tr></thead>
        <tbody>{docs.data.map((d) => <tr key={d.id}>
          <td>{d.number}</td><td>{EDOC_STATUS[d.status] ?? d.status}</td>
          <td>{d.responseCode ? `${d.responseCode}: ${d.responseDescription ?? ''}` : d.lastError ?? ''}</td><td>{d.attempts}</td>
          <td style={{ display: 'flex', gap: 4 }}>
            {can(EInvPerms.Send) && (d.status === 'pending' || d.status === 'send_error') && <button onClick={() => void send(d.id)}>Enviar</button>}
            <button onClick={() => void download(d, 'xml')}>XML</button>
            {d.status !== 'pending' && d.status !== 'send_error' && <button onClick={() => void download(d, 'cdr')}>CDR</button>}
          </td></tr>)}</tbody></table>
      {docs.data.some((d) => d.status === 'rejected') && <p><small>Un comprobante rechazado no se reenvía: debe corregirse con una nota de crédito y un comprobante nuevo (aún no disponible).</small></p>}
    </section>
  )
}
