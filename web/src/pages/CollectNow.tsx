import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { cur } from '../currency'
import { PAYMENT_METHODS, type CashAccountDto, type OpenItemDto, type PaymentSummary } from '../api/types'

/** Cobro directo desde el comprobante (venta al contado), sin pasar por «Cobranzas y pagos». */
export default function CollectNow({ docTypeCode, number }: { docTypeCode: string; number: string }) {
  const { api } = useSession()
  const items = useLoad<OpenItemDto>('/api/treasury/open-items?kind=receivable')
  const accounts = useLoad<CashAccountDto>('/api/treasury/accounts')
  const [accountId, setAccountId] = useState('')
  const [method, setMethod] = useState('cash')
  const [amount, setAmount] = useState('')
  const [reference, setReference] = useState('')
  const [msg, setMsg] = useState<string | null>(null)
  const [err, setErr] = useState<string | null>(null)

  const item = items.data.find((i) => i.docType === docTypeCode && i.number === number)

  const submit = async (e: FormEvent) => {
    e.preventDefault(); setErr(null)
    if (!item) return
    try {
      const p = await api.request<PaymentSummary>('/api/treasury/payments', { method: 'POST', body: {
        date: null, accountId, method, reference: reference || null, lines: [{ openItemId: item.id, amount: Number(amount || item.balance) }] } })
      setAmount(''); setReference(''); setMsg(`Cobro ${p.number} registrado por ${fmt(p.amount)}.`); await items.load()
    } catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }

  return (
    <div style={{ margin: '8px 0' }}>
      <Err msg={err ?? items.err ?? accounts.err} />
      {msg && <p role="status">{msg}</p>}
      {item && item.balance > 0 && !item.onHold && <form onSubmit={(e) => void submit(e)} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
        <span>Saldo por cobrar: <strong>{cur(item.currencyCode)}{fmt(item.balance)}</strong></span>
        <select value={accountId} onChange={(e) => setAccountId(e.target.value)} required aria-label="Cuenta de cobro"><option value="">Caja o banco…</option>{accounts.data.filter((a) => a.isActive && a.currencyCode === item.currencyCode).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select>
        <select value={method} onChange={(e) => setMethod(e.target.value)} aria-label="Medio de cobro">{Object.entries(PAYMENT_METHODS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
        <input inputMode="decimal" placeholder={String(item.balance)} value={amount} onChange={(e) => setAmount(e.target.value)} aria-label="Importe cobrado" />
        <input placeholder="N.º de operación" value={reference} onChange={(e) => setReference(e.target.value)} maxLength={60} />
        <button>Registrar cobro</button>
      </form>}
    </div>
  )
}
