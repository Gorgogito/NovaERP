import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { Permissions, type CurrencyDto, type ExchangeRateDto } from '../api/types'
import { todayPe } from '../dates'

export default function Currencies() {
  const { can } = useSession()
  const manage = can(Permissions.SettingsManage)
  const cur = useLoad<CurrencyDto>('/api/currencies')
  const rates = useLoad<ExchangeRateDto>('/api/exchange-rates?take=30')
  const [nc, setNc] = useState({ code: '', name: '', symbol: '', decimals: 2 })
  const [nr, setNr] = useState({ currencyCode: '', rateDate: todayPe(), buy: '', sell: '' })

  const addCur = (e: FormEvent) => { e.preventDefault(); void cur.act(() => cur.api.request('/api/currencies', { method: 'POST', body: { ...nc, code: nc.code.toUpperCase(), isActive: true } })).then((ok) => ok && setNc({ code: '', name: '', symbol: '', decimals: 2 })) }
  const addRate = (e: FormEvent) => { e.preventDefault(); void rates.act(() => rates.api.request('/api/exchange-rates', { method: 'PUT', body: { currencyCode: nr.currencyCode, rateDate: nr.rateDate, buy: Number(nr.buy), sell: Number(nr.sell), source: 'manual' } })) }
  const foreign = cur.data.filter((c) => !c.isLocal && c.isActive)

  return (
    <section>
      <h2>Monedas</h2><Err msg={cur.err} />
      <table><thead><tr><th>Código</th><th>Nombre</th><th>Símbolo</th><th>Decimales</th><th>Estado</th></tr></thead>
        <tbody>{cur.data.map((c) => <tr key={c.code}><td>{c.code}{c.isLocal ? ' (local)' : ''}</td><td>{c.name}</td><td>{c.symbol}</td><td>{c.decimals}</td>
          <td>{c.isActive ? 'Activa' : 'Inactiva'} {manage && !c.isLocal && <button onClick={() => void cur.act(() => cur.api.request(`/api/currencies/${c.code}`, { method: 'PUT', body: { ...c, isActive: !c.isActive } }))}>{c.isActive ? 'Desactivar' : 'Activar'}</button>}</td></tr>)}</tbody></table>
      {manage && <form onSubmit={addCur} style={{ display: 'flex', gap: 8, margin: '8px 0' }}>
        <input placeholder="USD" maxLength={3} value={nc.code} onChange={(e) => setNc({ ...nc, code: e.target.value })} required />
        <input placeholder="Nombre" value={nc.name} onChange={(e) => setNc({ ...nc, name: e.target.value })} required />
        <input placeholder="Símbolo" value={nc.symbol} onChange={(e) => setNc({ ...nc, symbol: e.target.value })} required />
        <input type="number" min={0} max={6} value={nc.decimals} onChange={(e) => setNc({ ...nc, decimals: Number(e.target.value) })} />
        <button>Agregar moneda</button></form>}

      <h2>Tipos de cambio</h2><Err msg={rates.err} />
      {manage && <form onSubmit={addRate} style={{ display: 'flex', gap: 8, margin: '8px 0' }}>
        <select value={nr.currencyCode} onChange={(e) => setNr({ ...nr, currencyCode: e.target.value })} required><option value="">Moneda</option>{foreign.map((c) => <option key={c.code}>{c.code}</option>)}</select>
        <input type="date" value={nr.rateDate} onChange={(e) => setNr({ ...nr, rateDate: e.target.value })} required />
        <input type="number" step="0.0001" min="0" placeholder="Compra" value={nr.buy} onChange={(e) => setNr({ ...nr, buy: e.target.value })} required />
        <input type="number" step="0.0001" min="0" placeholder="Venta" value={nr.sell} onChange={(e) => setNr({ ...nr, sell: e.target.value })} required />
        <button>Guardar</button></form>}
      <table><thead><tr><th>Fecha</th><th>Moneda</th><th>Compra</th><th>Venta</th><th>Fuente</th></tr></thead>
        <tbody>{rates.data.map((r) => <tr key={r.currencyCode + r.rateDate}><td>{r.rateDate}</td><td>{r.currencyCode}</td><td>{r.buy}</td><td>{r.sell}</td><td>{r.source}</td></tr>)}</tbody></table>
    </section>
  )
}
