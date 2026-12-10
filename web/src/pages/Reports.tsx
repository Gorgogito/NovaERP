import { useState } from 'react'
import { Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import type { BalanceSheetDto, IncomeStatementDto, LedgerDto, StatementSection, TrialBalanceDto } from '../api/types'
import { todayPe } from '../dates'

type Kind = 'trial' | 'ledger' | 'income' | 'balance'
const today = () => todayPe()
const yearStart = () => `${new Date().getFullYear()}-01-01`

const Section = ({ s }: { s: StatementSection }) => (
  <><h4>{s.title}</h4><table><tbody>{s.lines.map((l) => <tr key={l.accountCode}><td>{l.accountCode} {l.accountName}</td><td style={{ textAlign: 'right' }}>{fmt(l.amount)}</td></tr>)}
    <tr><th>Total</th><th style={{ textAlign: 'right' }}>{fmt(s.total)}</th></tr></tbody></table></>
)

export default function Reports() {
  const { api } = useSession()
  const [kind, setKind] = useState<Kind>('trial')
  const [from, setFrom] = useState(yearStart()), [to, setTo] = useState(today()), [account, setAccount] = useState('101')
  const [err, setErr] = useState<string | null>(null)
  const [result, setResult] = useState<unknown>(null)

  async function run() {
    setErr(null); setResult(null)
    const q = { trial: `trial-balance?from=${from}&to=${to}`, ledger: `ledger?account=${account}&from=${from}&to=${to}`, income: `income-statement?from=${from}&to=${to}`, balance: `balance-sheet?asOf=${to}` }[kind]
    try { setResult(await api.request(`/api/accounting/reports/${q}`)) } catch (e) { setErr(e instanceof Error ? e.message : 'Error') }
  }

  const tb = kind === 'trial' ? (result as TrialBalanceDto | null) : null
  const lg = kind === 'ledger' ? (result as LedgerDto | null) : null
  const is = kind === 'income' ? (result as IncomeStatementDto | null) : null
  const bs = kind === 'balance' ? (result as BalanceSheetDto | null) : null
  return (
    <section>
      <h2>Reportes contables</h2><Err msg={err} />
      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 8 }}>
        <select value={kind} onChange={(e) => { setKind(e.target.value as Kind); setResult(null) }}>
          <option value="trial">Balance de comprobación</option><option value="ledger">Libro mayor</option><option value="income">Estado de resultados</option><option value="balance">Estado de situación</option></select>
        {kind === 'ledger' && <input value={account} onChange={(e) => setAccount(e.target.value)} placeholder="Cuenta" size={8} />}
        {kind !== 'balance' && <label>Desde <input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></label>}
        <label>{kind === 'balance' ? 'Al' : 'Hasta'} <input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></label>
        <button onClick={() => void run()}>Generar</button>
      </div>
      {tb && <table><thead><tr><th>Cuenta</th><th>Debe</th><th>Haber</th><th>Saldo deudor</th><th>Saldo acreedor</th></tr></thead>
        <tbody>{tb.rows.map((r) => <tr key={r.accountCode}><td>{r.accountCode} {r.accountName}</td><td>{fmt(r.debit)}</td><td>{fmt(r.credit)}</td><td>{fmt(r.balanceDebit)}</td><td>{fmt(r.balanceCredit)}</td></tr>)}</tbody>
        <tfoot><tr><th>Totales</th><th>{fmt(tb.totalDebit)}</th><th>{fmt(tb.totalCredit)}</th><th /><th /></tr></tfoot></table>}
      {lg && <><h3>{lg.accountCode} {lg.accountName}</h3><p>Saldo inicial: {fmt(lg.openingBalance)}</p>
        <table><thead><tr><th>Fecha</th><th>Asiento</th><th>Glosa</th><th>Debe</th><th>Haber</th><th>Saldo</th></tr></thead>
          <tbody>{lg.rows.map((r, i) => <tr key={i}><td>{r.date}</td><td>{r.entryNumber}</td><td>{r.description}</td><td>{fmt(r.debit)}</td><td>{fmt(r.credit)}</td><td>{fmt(r.balance)}</td></tr>)}</tbody></table>
        <p>Saldo final: <strong>{fmt(lg.closingBalance)}</strong></p></>}
      {is && <><Section s={is.income} /><Section s={is.expenses} /><h4>Resultado: {fmt(is.netResult)}</h4></>}
      {bs && <><Section s={bs.assets} /><Section s={bs.liabilities} /><Section s={bs.equity} />
        <p>Resultado acumulado del ejercicio: {fmt(bs.periodResult)}</p>
        <p>Activo {fmt(bs.totalAssets)} · Pasivo + Patrimonio + Resultado {fmt(bs.totalLiabilitiesAndEquity)}</p></>}
      <p style={{ fontSize: 13, color: '#555' }}>Formatos de trabajo; no son los formatos oficiales para SUNAT/SMV.</p>
    </section>
  )
}
