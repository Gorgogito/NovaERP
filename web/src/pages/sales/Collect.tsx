import { useState, type FormEvent } from 'react'
import { Alert, Button, Card, Group, NumberInput, Select, SimpleGrid, Stack, Text, TextInput, Title } from '@mantine/core'
import { PAYMENT_METHODS, type CashAccountDto, type OpenItemDto, type PaymentSummary } from '../../api/types'
import { useSession } from '../../session'
import { useAction, useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'
import { notifications } from '@mantine/notifications'

/** Cobro directo desde el comprobante (venta al contado), sin pasar por «Cobranzas y pagos». */
export default function Collect({ docTypeCode, number }: { docTypeCode: string; number: string }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const items = useFetch<OpenItemDto[]>('/api/treasury/open-items?kind=receivable')
  const accounts = useFetch<CashAccountDto[]>('/api/treasury/accounts')
  const [accountId, setAccountId] = useState<string | null>(null)
  const [method, setMethod] = useState('cash')
  const [amount, setAmount] = useState<number | string>('')
  const [reference, setReference] = useState('')

  const item = items.data?.find((i) => i.docType === docTypeCode && i.number === number)
  const err = items.err ?? accounts.err
  if (err) return <Alert color="red">{err}</Alert>
  if (!item || item.balance <= 0 || item.onHold) return null

  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const p = await api.request<PaymentSummary>('/api/treasury/payments', { method: 'POST', body: {
      date: null, accountId, method, reference: reference || null, lines: [{ openItemId: item.id, amount: amount === '' ? item.balance : Number(amount) }] } })
    setAmount(''); setReference('')
    notifications.show({ color: 'teal', message: `Cobro ${p.number} registrado por ${money(p.amount, item.currencyCode)}.` })
    await items.reload()
  }) }

  return (
    <Card>
      <Group justify="space-between" mb="sm">
        <Title order={4}>Registrar cobro</Title>
        <Text>Saldo por cobrar <Text span fw={700}>{money(item.balance, item.currencyCode)}</Text></Text>
      </Group>
      <form onSubmit={submit}>
        <Stack>
          <SimpleGrid cols={{ base: 1, sm: 2, lg: 4 }}>
            <Select label="Caja o banco" placeholder={`Cuentas en ${item.currencyCode}`} required value={accountId} onChange={setAccountId}
              data={(accounts.data ?? []).filter((a) => a.isActive && a.currencyCode === item.currencyCode).map((a) => ({ value: a.id, label: `${a.code} · ${a.name}` }))} />
            <Select label="Medio" value={method} allowDeselect={false} onChange={(v) => v && setMethod(v)} data={Object.entries(PAYMENT_METHODS).map(([value, label]) => ({ value, label }))} />
            <NumberInput label="Importe" placeholder="Todo el saldo" value={amount} onChange={setAmount} min={0} decimalScale={2} thousandSeparator="," hideControls />
            <TextInput label="N.º de operación" value={reference} onChange={(e) => setReference(e.currentTarget.value)} maxLength={60} />
          </SimpleGrid>
          <Group justify="flex-end"><Button type="submit" loading={busy} disabled={!accountId}>Registrar cobro</Button></Group>
        </Stack>
      </form>
    </Card>
  )
}
