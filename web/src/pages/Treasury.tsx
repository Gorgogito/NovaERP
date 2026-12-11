import { useEffect, useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { todayPe } from '../dates'
import { CurrencySelect, cur } from '../currency'
import Openings from './Openings'
import BankStatement from './BankStatement'
import { TreasuryPerms, PAYMENT_METHODS, SUPPLIER_OR_SALE_DOC, PERCEPTION_REGIMES, EDOC_STATUS, type IgvRegimeStatus, type AccountMovements, type AgingRow, type CashAccountDto, type OpenItemDto, type PaymentSummary } from '../api/types'

type Kind = 'receivable' | 'payable'
type Regime = { retention?: string; perception?: string; certificate?: string; regime?: string }
const emptyAccount = { code: '', name: '', kind: 'bank', ledgerCode: '104', bankName: '', bankAccount: '', currencyCode: 'PEN' }

export default function Treasury() {
  const { can, api } = useSession()
  const [kind, setKind] = useState<Kind>('receivable')
  const items = useLoad<OpenItemDto>(`/api/treasury/open-items?kind=${kind}`)
  const aging = useLoad<AgingRow>(`/api/treasury/aging?kind=${kind}`)
  const payments = useLoad<PaymentSummary>(`/api/treasury/payments?kind=${kind}&take=50`)
  const accounts = useLoad<CashAccountDto>('/api/treasury/accounts')
  const [amounts, setAmounts] = useState<Record<string, string>>({})
  const [accountId, setAccountId] = useState('')
  const [rate, setRate] = useState('')
  const [closing, setClosing] = useState('')
  const [method, setMethod] = useState('transfer')
  const [acceptCash, setAcceptCash] = useState(false)
  const [reference, setReference] = useState('')
  const [regimes, setRegimes] = useState<Record<string, Regime>>({})
  const [agent, setAgent] = useState<IgvRegimeStatus>({ retentionAgent: false, perceptionAgent: false, retentionRate: 0.03 })
  useEffect(() => { api.request<IgvRegimeStatus>('/api/treasury/regimes').then(setAgent).catch(() => {}) }, [api])
  const [dam, setDam] = useState<{ accountId: string; damNumber: string; amount: string; date: string } | null>(null)
  const [date, setDate] = useState(() => todayPe())
  const [account, setAccount] = useState<typeof emptyAccount | null>(null)
  const [openings, setOpenings] = useState(false)
  const [statement, setStatement] = useState<CashAccountDto | null>(null)
  const [movements, setMovements] = useState<{ name: string; data: AccountMovements } | null>(null)
  const [reversing, setReversing] = useState<PaymentSummary | null>(null)
  const [reason, setReason] = useState('')
  const [err, setErr] = useState<string | null>(null)
  const [msg, setMsg] = useState<string | null>(null)

  const wrap = async (fn: () => Promise<unknown>) => { setErr(null); setMsg(null); try { await fn() } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  const refresh = () => Promise.all([items.load(), aging.load(), payments.load()])
  const verb = kind === 'receivable' ? 'Cobrar' : 'Pagar'
  const mayPay = can(kind === 'receivable' ? TreasuryPerms.Collect : TreasuryPerms.Pay)
  const selected = Object.entries(amounts)
  const total = selected.reduce((s, [, v]) => s + (Number(v) || 0), 0)
  // Retención y percepción del IGV: solo sobre facturas, y nunca en un depósito de detracción.
  const regimeRows = method === 'detraction' ? [] : selected.flatMap(([id]) => items.data.filter((i) => i.id === id && i.docType === '01' && i.balance > 0))
  const regimeSum = (k: 'retention' | 'perception') => regimeRows.reduce((s, i) => s + (Number(regimes[i.id]?.[k]) || 0), 0)
  const retention = regimeSum('retention'), perception = regimeSum('perception')
  const setRegime = (id: string, patch: Regime) => setRegimes({ ...regimes, [id]: { ...regimes[id], ...patch } })
  const switchKind = (k: Kind) => { setKind(k); setRegimes({}); setAcceptCash(false); setAmounts({}); setReversing(null); setErr(null); setMsg(null) }
  // Retención que se descontará al pagar (misma regla que el servidor: sobre el acumulado pagado).
  const cents = (v: number) => Math.round(v * 100 + 1e-7) / 100
  const withheld = kind === 'payable' ? selected.reduce((sum, [id, v]) => {
    const i = items.data.find((x) => x.id === id)
    if (!i?.withholdingRate || !(Number(v) > 0)) return sum
    const paid = i.amount + i.adjusted - i.balance
    return sum + cents((paid + Number(v)) * i.withholdingRate) - cents(paid * i.withholdingRate)
  }, 0) : 0
  const toggle = (i: OpenItemDto, on: boolean) => {
    const next = { ...amounts }
    if (on) next[i.id] = String(i.balance); else delete next[i.id]
    setAmounts(next)
  }

  // Al elegir el depósito de detracción, el importe propuesto es lo que falta depositar de cada documento.
  const chooseMethod = (m: string) => {
    setMethod(m)
    if (m !== 'detraction' && method !== 'detraction') return
    setAmounts(Object.fromEntries(selected.map(([id, v]) => {
      const i = items.data.find((x) => x.id === id)
      return [id, i ? String(m === 'detraction' ? i.detractionPending : i.balance) : v]
    })))
  }

  const pay = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    const p = await api.request<PaymentSummary>('/api/treasury/payments', { method: 'POST', body: {
      date, accountId, method, reference: reference || null, acceptNonDeductible: method === 'cash' && acceptCash, exchangeRate: rate.trim() === '' ? null : Number(rate), lines: selected.map(([openItemId, v]) => {
        const g = regimeRows.some((i) => i.id === openItemId) ? regimes[openItemId] : undefined
        return { openItemId, amount: Number(v), retention: Number(g?.retention) || 0, perception: Number(g?.perception) || 0, certificate: g?.certificate || null,
          perceptionRegime: kind === 'receivable' && Number(g?.perception) > 0 ? g?.regime || '01' : null }
      }) } })
    setAmounts({}); setRegimes({}); setReference(''); setAcceptCash(false); await refresh()
    setMsg(`${p.flow === 'in' ? 'Cobro' : 'Pago'} ${p.number} registrado por ${fmt(p.amount)}.${p.electronicNumber ? ` Comprobante ${p.electronicNumber}: ${EDOC_STATUS[p.electronicStatus ?? ''] ?? p.electronicStatus}.` : ''}`)
  }) }
  const saveAccount = (e: FormEvent) => { e.preventDefault(); if (!account) return; void wrap(async () => {
    await api.request('/api/treasury/accounts', { method: 'POST', body: { ...account, bankName: account.bankName || null, bankAccount: account.bankAccount || null, isActive: true } })
    setAccount(null); await accounts.load()
  }) }
  const showMovements = (a: CashAccountDto) => wrap(async () => setMovements({ name: a.name, data: await api.request<AccountMovements>(`/api/treasury/accounts/${a.id}/movements`) }))
  const reverse = (e: FormEvent) => { e.preventDefault(); if (!reversing) return; void wrap(async () => {
    const p = await api.request<PaymentSummary>(`/api/treasury/payments/${reversing.id}/reverse`, { method: 'POST', body: { reason } })
    setReversing(null); await refresh()
    if (!p.isReversed) setMsg('Se presentó el resumen de reversiones: el movimiento se revertirá cuando SUNAT/OSE lo acepte (vea «Facturación electrónica»).')
  }) }
  const saveDam = (e: FormEvent) => { e.preventDefault(); if (!dam) return; void wrap(async () => {
    const p = await api.request<PaymentSummary>('/api/treasury/import-perceptions', { method: 'POST', body: { ...dam, amount: Number(dam.amount) } })
    setDam(null); await refresh(); setMsg(`Percepción de importación registrada (${p.number}).`)
  }) }
  // Ajusta los saldos en moneda extranjera al tipo de cierre y extorna al día siguiente.
  const revalue = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    const r = await api.request<{ journalNumber: string; gain: number; loss: number }>('/api/treasury/revaluation', { method: 'POST', body: { date: closing } })
    setMsg(`Asiento ${r.journalNumber}: ganancia ${fmt(r.gain)}, pérdida ${fmt(r.loss)}`)
  }) }
  const reconcile = (p: PaymentSummary) => wrap(async () => {
    await api.request(`/api/treasury/payments/${p.id}/reconcile`, { method: 'POST', body: { date: p.reconciledOn ? null : todayPe() } })
    await payments.load()
  })

  return (
    <section>
      <h2>Cobranzas y pagos</h2>
      <div style={{ display: 'flex', gap: 8 }}>
        <button onClick={() => switchKind('receivable')} aria-current={kind === 'receivable'}>Por cobrar</button>
        <button onClick={() => switchKind('payable')} aria-current={kind === 'payable'}>Por pagar</button>
        {can(TreasuryPerms.Setup) && <button onClick={() => { setOpenings(!openings); setMsg(null) }} aria-expanded={openings}>Saldos iniciales</button>}
      </div>
      <Err msg={err ?? items.err ?? accounts.err} />
      {msg && <p role="status">{msg}</p>}
      {openings && <Openings accounts={accounts.data} onChange={refresh} />}

      <h3>{kind === 'receivable' ? 'Documentos por cobrar' : 'Documentos por pagar'}</h3>
      <table><thead><tr><th /><th>Documento</th><th>{kind === 'receivable' ? 'Cliente' : 'Proveedor'}</th><th>Vence</th><th>Días vencido</th><th>Importe</th><th>Saldo</th><th>Detracción por depositar</th><th>{verb}</th></tr></thead>
        <tbody>{items.data.map((i) => <tr key={i.id}>
          <td>{mayPay && !i.onHold && <input type="checkbox" checked={i.id in amounts} onChange={(e) => toggle(i, e.target.checked)} aria-label={`Elegir ${i.number}`} />}</td>
          <td>{SUPPLIER_OR_SALE_DOC[i.docType] ?? i.docType} {i.number}</td><td>{i.partnerName}</td><td>{i.dueDate}</td><td>{i.daysOverdue || '—'}</td>
          <td>{fmt(i.amount + i.adjusted)}</td><td>{cur(i.currencyCode)}{fmt(i.balance)}{i.balance < 0 && <small> (a favor)</small>}{i.onHold && <small> (anulación en curso)</small>}</td>
          <td>{i.detractionPending > 0 ? fmt(i.detractionPending) : '—'}</td>
          <td>{i.id in amounts && <input inputMode="decimal" value={amounts[i.id]} onChange={(e) => setAmounts({ ...amounts, [i.id]: e.target.value })} aria-label={`Importe ${i.number}`} />}</td></tr>)}</tbody></table>
      {items.data.length === 0 && <p><small>No hay documentos con saldo.</small></p>}

      {selected.length > 0 && <form onSubmit={pay} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', border: '1px solid #ccc', padding: 12, margin: '8px 0' }}>
        <select value={accountId} onChange={(e) => setAccountId(e.target.value)} required aria-label="Cuenta"><option value="">Caja o banco…</option>{accounts.data.filter((a) => a.isActive).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select>
        <select value={method} onChange={(e) => chooseMethod(e.target.value)} aria-label="Medio">{Object.entries(PAYMENT_METHODS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
        <input placeholder={method === 'detraction' ? 'N.º de constancia' : 'N.º de operación'} required={method === 'detraction'} value={reference} onChange={(e) => setReference(e.target.value)} maxLength={60} />
        <input type="date" value={date} onChange={(e) => setDate(e.target.value)} required aria-label="Fecha" />
        {(accounts.data.find((a) => a.id === accountId)?.currencyCode ?? 'PEN') !== 'PEN' && <input inputMode="decimal" placeholder="Tipo de cambio (vacío: SBS)" value={rate} onChange={(e) => setRate(e.target.value)} />}
        <strong>Total {cur(accounts.data.find((a) => a.id === accountId)?.currencyCode)}{fmt(Math.abs(total))}</strong>
        {withheld > 0 && <span>Retención de renta {fmt(withheld)}</span>}
        {(withheld > 0 || retention > 0 || perception > 0) && <strong>{kind === 'receivable' ? 'Entra a caja' : 'Sale de caja'} {fmt(Math.abs(total) - withheld - retention + perception)}</strong>}
        {regimeRows.length > 0 && <fieldset style={{ flexBasis: '100%' }}><legend>Retención o percepción del IGV (opcional)</legend>
          {regimeRows.map((i) => {
            const g = regimes[i.id] ?? {}
            const regime = g.regime || '01'
            const rate = kind === 'receivable' ? PERCEPTION_REGIMES[regime].rate : null
            const amount = Number(amounts[i.id]) || 0
            // Cuando la empresa retiene o percibe, el número del comprobante lo pone el sistema.
            const own = kind === 'payable' ? Number(g.retention) > 0 && agent.retentionAgent : Number(g.perception) > 0
            return <div key={i.id} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 4 }}>
              <span>{i.number}</span>
              <input inputMode="decimal" placeholder="Retención" value={g.retention ?? ''} onChange={(e) => setRegime(i.id, { retention: e.target.value })} aria-label={`Retención ${i.number}`} style={{ width: 100 }} />
              <button type="button" onClick={() => setRegime(i.id, { retention: String(cents(amount * agent.retentionRate)), perception: '' })}>{agent.retentionRate * 100} %</button>
              <input inputMode="decimal" placeholder="Percepción" value={g.perception ?? ''} onChange={(e) => setRegime(i.id, { perception: e.target.value })} aria-label={`Percepción ${i.number}`} style={{ width: 100 }} />
              {kind === 'receivable' && agent.perceptionAgent && <>
                <select value={regime} onChange={(e) => setRegime(i.id, { regime: e.target.value, perception: '' })} aria-label={`Régimen de percepción ${i.number}`}>{Object.entries(PERCEPTION_REGIMES).map(([k, v]) => <option key={k} value={k}>{v.name}</option>)}</select>
                <button type="button" onClick={() => setRegime(i.id, { perception: String(cents(amount * (rate ?? 0))), retention: '' })}>Percibir</button></>}
              {own ? <small>El comprobante se emite al registrar.</small>
                : <input placeholder="N.º de comprobante" value={g.certificate ?? ''} onChange={(e) => setRegime(i.id, { certificate: e.target.value })} maxLength={20} aria-label={`Comprobante ${i.number}`} />}
            </div>
          })}
        </fieldset>}
        {kind === 'payable' && method === 'cash' && <label><input type="checkbox" checked={acceptCash} onChange={(e) => setAcceptCash(e.target.checked)} /> Pagar en efectivo aunque supere el umbral de bancarización (sin deducción ni crédito fiscal)</label>}
        <button>Registrar {kind === 'receivable' ? 'cobro' : 'pago'}</button>
      </form>}

      <h3>Antigüedad de saldos</h3>
      <table><thead><tr><th>Tercero</th><th>Por vencer</th><th>1–30</th><th>31–60</th><th>61–90</th><th>Más de 90</th><th>Total</th></tr></thead>
        <tbody>{aging.data.map((a) => <tr key={`${a.partnerId}-${a.currencyCode}`}><td>{a.partnerName}{a.currencyCode !== 'PEN' && <small> · {a.currencyCode}</small>}</td><td>{fmt(a.current)}</td><td>{fmt(a.days1To30)}</td><td>{fmt(a.days31To60)}</td><td>{fmt(a.days61To90)}</td><td>{fmt(a.over90)}</td><td><strong>{fmt(a.total)}</strong></td></tr>)}</tbody></table>

      <h3>{kind === 'receivable' ? 'Cobros' : 'Pagos'} registrados</h3>
      <table><thead><tr><th>Número</th><th>Fecha</th><th>Tercero</th><th>Cuenta</th><th>Importe</th><th>Asiento</th><th>Retención / percepción</th><th>Conciliado</th><th /></tr></thead>
        <tbody>{payments.data.map((p) => <tr key={p.id}><td>{p.number}</td><td>{p.date}</td><td>{p.partnerName}</td><td>{p.accountName}</td><td>{cur(p.currencyCode)}{fmt(p.amount)}</td><td>{p.journalNumber}</td><td>{p.electronicNumber ? `${p.electronicNumber} (${p.isReversed && p.electronicStatus === 'accepted' ? 'Anulado' : EDOC_STATUS[p.electronicStatus ?? ''] ?? p.electronicStatus})` : '—'}</td><td>{p.reconciledOn ?? '—'}</td>
          <td style={{ display: 'flex', gap: 4 }}>{p.isReversed ? 'Revertido' : <>
            {can(TreasuryPerms.Reconcile) && <button onClick={() => void reconcile(p)}>{p.reconciledOn ? 'Desconciliar' : 'Conciliar'}</button>}
            {can(TreasuryPerms.Reverse) && !p.reconciledOn && <button onClick={() => { setReversing(p); setReason('') }}>Revertir</button>}</>}</td></tr>)}</tbody></table>
      {reversing && <form onSubmit={reverse} style={{ display: 'flex', gap: 8, margin: '8px 0' }}>
        <input placeholder={`Motivo para revertir ${reversing.number}`} value={reason} onChange={(e) => setReason(e.target.value)} minLength={3} maxLength={200} required style={{ flex: 1 }} />
        <button>Confirmar reversa</button><button type="button" onClick={() => setReversing(null)}>Cancelar</button></form>}

      {kind === 'payable' && can(TreasuryPerms.Pay) && (dam
        ? <form onSubmit={saveDam} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', margin: '8px 0' }}>
          <input placeholder="Número de DAM" value={dam.damNumber} onChange={(e) => setDam({ ...dam, damNumber: e.target.value })} minLength={3} maxLength={40} required />
          <input inputMode="decimal" placeholder="Percepción pagada" value={dam.amount} onChange={(e) => setDam({ ...dam, amount: e.target.value })} required />
          <select value={dam.accountId} onChange={(e) => setDam({ ...dam, accountId: e.target.value })} required aria-label="Cuenta del pago"><option value="">Caja o banco…</option>{accounts.data.filter((a) => a.isActive).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select>
          <input type="date" value={dam.date} onChange={(e) => setDam({ ...dam, date: e.target.value })} required aria-label="Fecha de pago" />
          <button>Registrar percepción de importación</button><button type="button" onClick={() => setDam(null)}>Cancelar</button></form>
        : <button onClick={() => setDam({ accountId: '', damNumber: '', amount: '', date: todayPe() })}>Percepción de importación…</button>)}

      <h3>Caja y bancos</h3>
      <table><thead><tr><th>Código</th><th>Nombre</th><th>Cuenta contable</th><th>Número</th><th /></tr></thead>
        <tbody>{accounts.data.map((a) => <tr key={a.id}><td>{a.code}</td><td>{a.name}{a.currencyCode !== 'PEN' && <small> · {a.currencyCode}</small>}</td><td>{a.ledgerCode}</td><td>{a.bankAccount ?? '—'}</td><td style={{ display: 'flex', gap: 4 }}><button onClick={() => void showMovements(a)}>Movimientos</button><button onClick={() => setStatement(a)}>Extracto</button></td></tr>)}</tbody></table>
      {statement && <BankStatement key={statement.id} account={statement} onChange={payments.load} onClose={() => setStatement(null)} />}
      {can(TreasuryPerms.Reconcile) && <form onSubmit={revalue} style={{ display: 'flex', gap: 8, alignItems: 'center', margin: '8px 0' }}>
        <label>Diferencia de cambio al cierre <input type="date" value={closing} onChange={(e) => setClosing(e.target.value)} required /></label>
        <button>Registrar ajuste</button>
      </form>}
      {can(TreasuryPerms.Setup) && !account && <button onClick={() => setAccount(emptyAccount)}>Nueva cuenta</button>}
      {account && <form onSubmit={saveAccount} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', margin: '8px 0' }}>
        <input placeholder="Código" value={account.code} onChange={(e) => setAccount({ ...account, code: e.target.value })} maxLength={12} required style={{ width: 90 }} />
        <input placeholder="Nombre" value={account.name} onChange={(e) => setAccount({ ...account, name: e.target.value })} required />
        <select value={account.kind} onChange={(e) => setAccount({ ...account, kind: e.target.value, ledgerCode: e.target.value === 'cash' ? '101' : '104' })} aria-label="Tipo"><option value="bank">Banco</option><option value="cash">Caja</option></select>
        <input placeholder="Cuenta contable" value={account.ledgerCode} onChange={(e) => setAccount({ ...account, ledgerCode: e.target.value })} required style={{ width: 110 }} />
        <input placeholder="Banco" value={account.bankName} onChange={(e) => setAccount({ ...account, bankName: e.target.value })} />
        <input placeholder="Número de cuenta" value={account.bankAccount} onChange={(e) => setAccount({ ...account, bankAccount: e.target.value })} />
        <CurrencySelect value={account.currencyCode} onChange={(currencyCode) => setAccount({ ...account, currencyCode })} />
        <button>Guardar</button><button type="button" onClick={() => setAccount(null)}>Cancelar</button></form>}
      {movements && <div style={{ border: '1px solid #888', padding: 12, marginTop: 8 }}>
        <strong>{movements.name}</strong> · saldo inicial {fmt(movements.data.opening)} · saldo final {fmt(movements.data.closing)}
        <p><small>Solo cobros y pagos registrados aquí; no incluye asientos manuales sobre la cuenta contable.</small></p>
        <table><thead><tr><th>Fecha</th><th>Número</th><th>Tercero</th><th>Entra</th><th>Sale</th><th>Conciliado</th></tr></thead>
          <tbody>{movements.data.rows.map((p) => <tr key={p.id}><td>{p.date}</td><td>{p.number}</td><td>{p.partnerName}</td><td>{p.flow === 'in' ? fmt(p.amount) : ''}</td><td>{p.flow === 'out' ? fmt(p.amount) : ''}</td><td>{p.reconciledOn ?? '—'}</td></tr>)}</tbody></table>
        <button onClick={() => setMovements(null)}>Cerrar</button>
      </div>}
    </section>
  )
}
