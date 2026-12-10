import { useState } from 'react'
import { useLoad, Err } from './useLoad'
import Destinations from './Destinations'
import { useSession } from '../session'
import { fmt } from '../money'
import { AccPerms, type PeriodDto } from '../api/types'

export default function Periods() {
  const { can } = useSession()
  const p = useLoad<PeriodDto>('/api/accounting/periods')
  const [msg, setMsg] = useState<string | null>(null)
  const destinations = (x: PeriodDto) => { setMsg(null); void p.act(async () => {
    const r = await p.api.request<{ number: string; amount: number }>(`/api/accounting/periods/${x.year}/${x.month}/destinations`, { method: 'POST' })
    setMsg(`Asiento de destino ${r.number} por ${fmt(r.amount)}.`)
  }) }
  return (
    <section>
      <h2>Periodos contables</h2><Err msg={p.err} />
      {msg && <p role="status">{msg}</p>}
      <p style={{ fontSize: 13, color: '#555' }}>Los periodos se crean abiertos al registrar el primer asiento. Un periodo cerrado no admite asientos.</p>
      <table><thead><tr><th>Periodo</th><th>Estado</th><th /></tr></thead>
        <tbody>{p.data.map((x) => <tr key={`${x.year}-${x.month}`}><td>{x.year}-{String(x.month).padStart(2, '0')}</td><td>{x.status === 'open' ? 'Abierto' : 'Cerrado'}</td>
          <td>{can(AccPerms.PeriodsManage) && <button onClick={() => void p.act(() => p.api.request(`/api/accounting/periods/${x.year}/${x.month}/${x.status === 'open' ? 'close' : 'reopen'}`, { method: 'POST' }))}>{x.status === 'open' ? 'Cerrar' : 'Reabrir'}</button>}
            {x.status === 'open' && can(AccPerms.EntriesPost) && <button onClick={() => destinations(x)}>Asiento de destino</button>}</td></tr>)}</tbody></table>
      <Destinations />
    </section>
  )
}
