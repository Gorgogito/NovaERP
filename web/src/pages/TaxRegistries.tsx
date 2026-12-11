import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { Err } from './useLoad'
import { useSession } from '../session'
import { Permissions, TAX_REGISTRIES, type TaxRegistryStatus } from '../api/types'

/** Padrones de SUNAT cargados por la empresa: excluyen de la retención o percepción a quienes figuran en ellos. */
export default function TaxRegistries() {
  const { can, api } = useSession()
  const [status, setStatus] = useState<TaxRegistryStatus>({ counts: [], matches: [] })
  const [kind, setKind] = useState('good_taxpayer')
  const [content, setContent] = useState('')
  const [ruc, setRuc] = useState('')
  const [searched, setSearched] = useState('')
  const [err, setErr] = useState<string | null>(null)
  const [msg, setMsg] = useState<string | null>(null)

  const wrap = useCallback(async (fn: () => Promise<unknown>) => { setErr(null); setMsg(null); try { await fn() } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }, [])
  const load = useCallback(async (q = '') => setStatus(await api.request<TaxRegistryStatus>(`/api/tax-registry${q ? `?ruc=${encodeURIComponent(q)}` : ''}`)), [api])
  useEffect(() => { void wrap(() => load()) }, [wrap, load])

  const upload = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    const r = await api.request<{ imported: number; ignored: number }>(`/api/tax-registry/${kind}`, { method: 'POST', body: { content } })
    setContent(''); await load(); setMsg(`Padrón reemplazado: ${r.imported} contribuyentes (${r.ignored} líneas sin RUC ignoradas).`)
  }) }
  const search = (e: FormEvent) => { e.preventDefault(); void wrap(async () => { await load(ruc.trim()); setSearched(ruc.trim()) }) }

  return (
    <div>
      <h3>Padrones de SUNAT</h3>
      <Err msg={err} />
      {msg && <p role="status">{msg}</p>}
      <p><small>Descargue los padrones del portal de SUNAT y cárguelos aquí; el sistema no los actualiza solo.</small></p>
      <ul>{Object.entries(TAX_REGISTRIES).map(([k, v]) => <li key={k}>{v}: {status.counts.find((c) => c.kind === k)?.count ?? 0}</li>)}</ul>
      <form onSubmit={search} style={{ display: 'flex', gap: 8, margin: '8px 0' }}>
        <input placeholder="Consultar un RUC" value={ruc} onChange={(e) => setRuc(e.target.value)} maxLength={11} required /><button>Consultar</button>
        {searched && <span>{status.matches.length ? status.matches.map((m) => TAX_REGISTRIES[m.kind]).join(', ') : `${searched} no figura en los padrones cargados`}</span>}
      </form>
      {can(Permissions.SettingsManage) && <form onSubmit={upload} style={{ display: 'flex', gap: 8, flexDirection: 'column', maxWidth: 640 }}>
        <select value={kind} onChange={(e) => setKind(e.target.value)} aria-label="Padrón">{Object.entries(TAX_REGISTRIES).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
        <input type="file" accept=".txt,.csv" aria-label="Archivo del padrón" onChange={(e) => { const f = e.target.files?.[0]; if (f) void f.text().then(setContent) }} />
        <textarea placeholder="Una línea por contribuyente: RUC|Razón social|dd/mm/aaaa" value={content} onChange={(e) => setContent(e.target.value)} rows={5} required aria-label="Contenido del padrón" />
        <small>Cargar reemplaza todo el padrón elegido.</small>
        <button>Reemplazar padrón</button>
      </form>}
    </div>
  )
}
