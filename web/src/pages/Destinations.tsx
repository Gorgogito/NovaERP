import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { AccPerms, type AccountDto, type DestinationRule } from '../api/types'

/** Reparto de los gastos por naturaleza (62 a 68) entre cuentas de la clase 9, para los asientos de destino. */
export default function Destinations() {
  const { api, can } = useSession()
  const rules = useLoad<DestinationRule>('/api/accounting/destinations')
  const accounts = useLoad<AccountDto>('/api/accounting/accounts?onlyActive=true')
  const targets = accounts.data.filter((a) => a.isPosting && a.code.startsWith('9'))
  const [prefix, setPrefix] = useState('')
  const [first, setFirst] = useState({ code: '', percent: '100' })
  const [second, setSecond] = useState('')

  const save = (rule: DestinationRule) => rules.act(() => api.request('/api/accounting/destinations', { method: 'PUT', body: rule }))
  const submit = (e: FormEvent) => { e.preventDefault(); void (async () => {
    const percent = Number(first.percent)
    const shares = [{ targetCode: first.code, percent }]
    if (percent < 100) shares.push({ targetCode: second, percent: Math.round((100 - percent) * 100) / 100 })
    if (await save({ sourcePrefix: prefix, shares })) { setPrefix(''); setFirst({ code: '', percent: '100' }); setSecond('') }
  })() }
  const select = (value: string, onChange: (v: string) => void, label: string) => (
    <select value={value} onChange={(e) => onChange(e.target.value)} required aria-label={label}><option value="">{label}…</option>
      {targets.map((a) => <option key={a.code} value={a.code}>{a.code} · {a.name}</option>)}</select>)

  return (
    <div style={{ marginTop: 16 }}>
      <h3>Reparto para asientos de destino</h3>
      <Err msg={rules.err} />
      {rules.data.length > 0 && <table><thead><tr><th>Cuentas de gasto</th><th>Destino</th><th /></tr></thead>
        <tbody>{rules.data.map((r) => <tr key={r.sourcePrefix}><td>{r.sourcePrefix}…</td><td>{r.shares.map((s) => `${s.targetCode} (${s.percent} %)`).join(', ')}</td>
          <td>{can(AccPerms.AccountsManage) && <button onClick={() => void save({ sourcePrefix: r.sourcePrefix, shares: [] })}>Quitar</button>}</td></tr>)}</tbody></table>}
      {can(AccPerms.AccountsManage) && (targets.length === 0
        ? <p><small>No hay cuentas de la clase 9: cárguelas desde «Plan de cuentas».</small></p>
        : <form onSubmit={submit} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginTop: 8 }}>
          <input placeholder="Gasto (p. ej. 63)" value={prefix} onChange={(e) => setPrefix(e.target.value)} pattern="6[2-8][0-9]*" required style={{ width: 140 }} />
          {select(first.code, (code) => setFirst({ ...first, code }), 'Destino')}
          <input inputMode="decimal" value={first.percent} onChange={(e) => setFirst({ ...first, percent: e.target.value })} aria-label="Porcentaje" style={{ width: 70 }} /> %
          {Number(first.percent) < 100 && select(second, setSecond, 'Resto a')}
          <button>Guardar reparto</button>
        </form>)}
    </div>
  )
}
