import { useState, type FormEvent } from 'react'
import { Alert, Button, Card, Group, NumberInput, Select, Stack, Text, TextInput, Title } from '@mantine/core'
import { AccPerms, type AccountDto, type DestinationRule } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import { useAction, useFetch } from '../../ui/hooks'

const NONE: never[] = []

/** Reparto de los gastos por naturaleza (62 a 68) entre cuentas de la clase 9, para los asientos de destino. */
export default function Destinations() {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const rules = useFetch<DestinationRule[]>('/api/accounting/destinations')
  const manage = can(AccPerms.AccountsManage)
  // Las cuentas solo hacen falta para editar; quien solo consulta no necesita leer el plan.
  const accounts = useFetch<AccountDto[]>(manage ? '/api/accounting/accounts?onlyActive=true' : null)
  const targets = (accounts.data ?? []).filter((a) => a.isPosting && a.code.startsWith('9')).map((a) => ({ value: a.code, label: `${a.code} · ${a.name}` }))
  const [prefix, setPrefix] = useState('')
  const [first, setFirst] = useState('')
  const [percent, setPercent] = useState<number | string>(100)
  const [second, setSecond] = useState('')

  const save = (rule: DestinationRule, success: string) => run(async () => { await api.request('/api/accounting/destinations', { method: 'PUT', body: rule }); await rules.reload() }, success)
  const submit = (e: FormEvent) => { e.preventDefault(); void (async () => {
    const p = Number(percent)
    const shares = [{ targetCode: first, percent: p }]
    if (p < 100) shares.push({ targetCode: second, percent: Math.round((100 - p) * 100) / 100 })
    if (await save({ sourcePrefix: prefix, shares }, 'Reparto guardado.')) { setPrefix(''); setFirst(''); setPercent(100); setSecond('') }
  })() }

  const columns: Column<DestinationRule>[] = [
    { key: 'prefix', header: 'Cuentas de gasto', value: (r) => r.sourcePrefix, render: (r) => `${r.sourcePrefix}…` },
    { key: 'shares', header: 'Destino', value: (r) => r.shares.map((s) => s.targetCode).join(' '), render: (r) => r.shares.map((s) => `${s.targetCode} (${s.percent} %)`).join(', ') },
    { key: 'actions', header: '', value: () => '', render: (r) => manage && <Button size="compact-sm" variant="default" color="red" loading={busy} onClick={() => void save({ sourcePrefix: r.sourcePrefix, shares: [] }, 'Reparto quitado.')}>Quitar</Button> },
  ]
  return (
    <Card>
      <Stack>
        <Title order={4}>Reparto para asientos de destino</Title>
        {(rules.err ?? accounts.err) && <Alert color="red">{rules.err ?? accounts.err}</Alert>}
        <DataTable data={rules.data ?? NONE} columns={columns} rowKey={(r) => r.sourcePrefix} loading={rules.loading} empty="Aún no hay repartos definidos." />
        {manage && (targets.length === 0
          ? <Text size="sm" c="dimmed">No hay cuentas de la clase 9: cárguelas desde «Plan de cuentas».</Text>
          : <form onSubmit={submit}><Group align="flex-end">
            <TextInput label="Gasto" placeholder="p. ej. 63" value={prefix} onChange={(e) => setPrefix(e.currentTarget.value)} pattern="6[2-8][0-9]*" required w={120} />
            <Select label="Destino" searchable data={targets} value={first || null} onChange={(v) => setFirst(v ?? '')} required miw={220} />
            <NumberInput label="Porcentaje" value={percent} onChange={setPercent} min={1} max={100} decimalScale={2} suffix=" %" hideControls w={110} />
            {Number(percent) < 100 && <Select label="Resto a" searchable data={targets} value={second || null} onChange={(v) => setSecond(v ?? '')} required miw={220} />}
            <Button type="submit" loading={busy}>Guardar reparto</Button>
          </Group></form>)}
      </Stack>
    </Card>
  )
}
