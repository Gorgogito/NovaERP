import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Group, Modal, NumberInput, Select, Stack, TextInput, Title } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconPlus } from '@tabler/icons-react'
import { Permissions, type CurrencyDto, type ExchangeRateDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { date } from '../../ui/format'

const NONE: never[] = []

export default function Currencies() {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const currencies = useFetch<CurrencyDto[]>('/api/currencies')
  const rates = useFetch<ExchangeRateDto[]>('/api/exchange-rates?take=30')
  const [adding, setAdding] = useState(false)
  const manage = can(Permissions.SettingsManage)
  const foreign = (currencies.data ?? []).filter((c) => !c.isLocal && c.isActive)
  const toggle = (c: CurrencyDto) => void run(async () => {
    await api.request(`/api/currencies/${c.code}`, { method: 'PUT', body: { ...c, isActive: !c.isActive } }); await currencies.reload()
  }, c.isActive ? 'Moneda desactivada.' : 'Moneda activada.')

  const currencyColumns: Column<CurrencyDto>[] = [
    { key: 'code', header: 'Código', value: (c) => c.code, render: (c) => <>{c.code}{c.isLocal && <Badge ml="xs" variant="outline" color="gray">Local</Badge>}</> },
    { key: 'name', header: 'Nombre', value: (c) => c.name },
    { key: 'symbol', header: 'Símbolo', value: (c) => c.symbol },
    { key: 'decimals', header: 'Decimales', value: (c) => c.decimals, numeric: true },
    { key: 'status', header: 'Estado', value: (c) => (c.isActive ? 'Activa' : 'Inactiva'), render: (c) => <Badge color={c.isActive ? 'teal' : 'gray'} variant="light">{c.isActive ? 'Activa' : 'Inactiva'}</Badge> },
    { key: 'actions', header: '', value: () => '', render: (c) => manage && !c.isLocal && <Button size="compact-sm" variant="default" loading={busy} onClick={() => toggle(c)}>{c.isActive ? 'Desactivar' : 'Activar'}</Button> },
  ]
  const rateColumns: Column<ExchangeRateDto>[] = [
    { key: 'date', header: 'Fecha', value: (r) => r.rateDate, nowrap: true, render: (r) => date(r.rateDate) },
    { key: 'currency', header: 'Moneda', value: (r) => r.currencyCode },
    { key: 'buy', header: 'Compra', value: (r) => r.buy, numeric: true },
    { key: 'sell', header: 'Venta', value: (r) => r.sell, numeric: true },
    { key: 'source', header: 'Fuente', value: (r) => r.source },
  ]
  return (
    <Stack>
      <PageHeader title="Monedas">{manage && <Button leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Nueva moneda</Button>}</PageHeader>
      {(currencies.err ?? rates.err) && <Alert color="red">{currencies.err ?? rates.err}</Alert>}
      <Card><DataTable data={currencies.data ?? NONE} columns={currencyColumns} rowKey={(c) => c.code} loading={currencies.loading} /></Card>
      <Card>
        <Stack>
          <Title order={4}>Tipos de cambio</Title>
          {manage && <RateForm currencies={foreign.map((c) => c.code)} onSaved={rates.reload} />}
          <DataTable data={rates.data ?? NONE} columns={rateColumns} rowKey={(r) => r.currencyCode + r.rateDate} loading={rates.loading} empty="Aún no hay tipos de cambio." />
        </Stack>
      </Card>
      {adding && <NewCurrency onClose={() => setAdding(false)} onSaved={currencies.reload} />}
    </Stack>
  )
}

function RateForm({ currencies, onSaved }: { currencies: string[]; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [code, setCode] = useState<string | null>(null)
  const [day, setDay] = useState<string | null>(todayPe())
  const [buy, setBuy] = useState<number | string>('')
  const [sell, setSell] = useState<number | string>('')
  const submit = (e: FormEvent) => { e.preventDefault(); if (!code || !day) return; void run(async () => {
    await api.request('/api/exchange-rates', { method: 'PUT', body: { currencyCode: code, rateDate: day, buy: Number(buy), sell: Number(sell), source: 'manual' } }); await onSaved()
  }, 'Tipo de cambio guardado.') }
  return (
    <form onSubmit={submit}><Group align="flex-end">
      <Select label="Moneda" data={currencies} value={code} onChange={setCode} required w={110} />
      <DateInput label="Fecha" value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required w={150} />
      <NumberInput label="Compra" value={buy} onChange={setBuy} min={0.0001} decimalScale={4} hideControls required w={110} />
      <NumberInput label="Venta" value={sell} onChange={setSell} min={0.0001} decimalScale={4} hideControls required w={110} />
      <Button type="submit" loading={busy}>Guardar</Button>
    </Group></form>
  )
}

function NewCurrency({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState<{ code: string; name: string; symbol: string; decimals: number | string }>({ code: '', name: '', symbol: '', decimals: 2 })
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/currencies', { method: 'POST', body: { ...f, code: f.code.toUpperCase(), decimals: Number(f.decimals), isActive: true } }); onClose(); await onSaved()
  }, 'Moneda creada.') }
  return (
    <Modal opened onClose={onClose} title="Nueva moneda">
      <form onSubmit={submit}><Stack>
        <TextInput label="Código" placeholder="USD" maxLength={3} value={f.code} onChange={(e) => setF({ ...f, code: e.currentTarget.value.toUpperCase() })} required data-autofocus />
        <TextInput label="Nombre" value={f.name} onChange={(e) => setF({ ...f, name: e.currentTarget.value })} required />
        <TextInput label="Símbolo" value={f.symbol} onChange={(e) => setF({ ...f, symbol: e.currentTarget.value })} required />
        <NumberInput label="Decimales" value={f.decimals} min={0} max={6} allowDecimal={false} onChange={(v) => setF({ ...f, decimals: v })} />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Crear moneda</Button></Group>
      </Stack></form>
    </Modal>
  )
}
