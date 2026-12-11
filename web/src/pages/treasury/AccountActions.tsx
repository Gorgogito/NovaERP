import { useState, type FormEvent } from 'react'
import { Button, Group, Modal, NumberInput, Select, Stack, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { type CashAccountDto } from '../../api/types'
import { useSession } from '../../session'
import { useAction, useFetch } from '../../ui/hooks'
import { todayPe } from '../../dates'

interface Props { account: CashAccountDto; onClose: () => void; onDone: () => Promise<void> }

function Footer({ busy, onClose, label }: { busy: boolean; onClose: () => void; label: string }) {
  return <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>{label}</Button></Group>
}

/** Pago de un tributo por pagar (cuenta 40) con cargo a esta caja o banco; con la cuenta de detracciones paga con esos fondos. */
export function TaxPaymentModal({ account, onClose, onDone }: Props) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [tax, setTax] = useState('40111')
  const [amount, setAmount] = useState<number | string>('')
  const [day, setDay] = useState<string | null>(todayPe())
  const [reference, setReference] = useState('')
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/treasury/tax-payments', { method: 'POST', body: { date: day, accountId: account.id, taxAccount: tax, amount: Number(amount), reference: reference || null } })
    onClose(); await onDone()
  }, 'Pago de tributo registrado.') }
  return (
    <Modal opened onClose={onClose} title="Pagar un tributo">
      <form onSubmit={submit}><Stack>
        <Text size="sm" c="dimmed">Se carga la cuenta del tributo por pagar y se abona {account.ledgerCode} ({account.name}).</Text>
        <TextInput label="Cuenta del tributo (grupo 40)" description="Por ejemplo 40111 (IGV) o 4017 (renta)" value={tax} onChange={(e) => setTax(e.currentTarget.value)} maxLength={10} required />
        <NumberInput label="Importe (S/)" value={amount} onChange={setAmount} min={0.01} decimalScale={2} thousandSeparator="," hideControls required />
        <DateInput label="Fecha" value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required />
        <TextInput label="Referencia" description="Por ejemplo, el formulario o la constancia de pago" value={reference} onChange={(e) => setReference(e.currentTarget.value)} maxLength={100} />
        <Footer busy={busy} onClose={onClose} label="Registrar pago" />
      </Stack></form>
    </Modal>
  )
}

/** Traspaso a otra caja o banco en soles, por ejemplo para liberar fondos de la cuenta de detracciones. */
export function TransferModal({ account, onClose, onDone }: Props) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const accounts = useFetch<CashAccountDto[]>('/api/treasury/accounts')
  const [to, setTo] = useState<string | null>(null)
  const [amount, setAmount] = useState<number | string>('')
  const [day, setDay] = useState<string | null>(todayPe())
  const [reference, setReference] = useState('')
  const options = (accounts.data ?? []).filter((a) => a.isActive && a.id !== account.id && a.currencyCode === 'PEN').map((a) => ({ value: a.id, label: `${a.code} · ${a.name} (${a.ledgerCode})` }))
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/treasury/transfers', { method: 'POST', body: { date: day, fromAccountId: account.id, toAccountId: to, amount: Number(amount), reference: reference || null } })
    onClose(); await onDone()
  }, 'Traspaso registrado.') }
  return (
    <Modal opened onClose={onClose} title="Traspasar a otra cuenta">
      <form onSubmit={submit}><Stack>
        <Text size="sm" c="dimmed">Sale de {account.name} ({account.ledgerCode}) y entra a la cuenta que elija; las dos deben tener cuentas contables distintas.</Text>
        <Select label="Cuenta de destino" data={options} value={to} onChange={setTo} searchable required nothingFoundMessage="Sin cuentas en soles" />
        <NumberInput label="Importe (S/)" value={amount} onChange={setAmount} min={0.01} decimalScale={2} thousandSeparator="," hideControls required />
        <DateInput label="Fecha" value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required />
        <TextInput label="Referencia" value={reference} onChange={(e) => setReference(e.currentTarget.value)} maxLength={100} />
        <Footer busy={busy} onClose={onClose} label="Registrar traspaso" />
      </Stack></form>
    </Modal>
  )
}
