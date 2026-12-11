import { useState, type FormEvent } from 'react'
import { ActionIcon, Alert, Button, Card, Group, NumberInput, Select, SimpleGrid, Stack, Table, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconPlus, IconTrash } from '@tabler/icons-react'
import { Link, useNavigate } from 'react-router'
import { type AccountDto, type JournalEntryDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'

interface Line { key: number; account: string; debit: number | string; credit: number | string }
let nextKey = 0
const blank = (): Line => ({ key: ++nextKey, account: '', debit: '', credit: '' })
const cents = (v: number | string) => Math.round(Number(v || 0) * 100)

export default function EntryForm() {
  const { api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  const accounts = useFetch<AccountDto[]>('/api/accounting/accounts?onlyActive=true')
  const [day, setDay] = useState<string | null>(todayPe())
  const [desc, setDesc] = useState('')
  const [lines, setLines] = useState<Line[]>([blank(), blank()])
  const [tried, setTried] = useState(false)

  const set = (key: number, p: Partial<Line>) => setLines((all) => all.map((l) => (l.key === key ? { ...l, ...p } : l)))
  const options = (accounts.data ?? []).filter((a) => a.isPosting).map((a) => ({ value: a.code, label: `${a.code} · ${a.name}` }))
  const totalD = lines.reduce((s, l) => s + cents(l.debit), 0), totalC = lines.reduce((s, l) => s + cents(l.credit), 0)
  const balanced = totalD === totalC && totalD > 0
  const lineError = (l: Line) => (!l.account ? 'Elija la cuenta' : cents(l.debit) === 0 && cents(l.credit) === 0 ? 'Indique debe o haber' : null)
  const invalid = !day || !desc.trim() || lines.some((l) => lineError(l)) || !balanced

  const submit = (e: FormEvent) => {
    e.preventDefault(); setTried(true)
    if (invalid) return
    void run(async () => {
      const saved = await api.request<JournalEntryDto>('/api/accounting/entries', { method: 'POST', body: { date: day, description: desc.trim(), reference: null,
        lines: lines.map((l) => ({ accountCode: l.account, debit: cents(l.debit) / 100, credit: cents(l.credit) / 100 })) } })
      navigate(`/contabilidad/asientos/${saved.id}`)
    }, 'Asiento registrado.')
  }

  return (
    <form onSubmit={submit} noValidate>
      <Stack>
        <PageHeader title="Nuevo asiento" back={{ to: '/contabilidad/asientos', label: 'Asientos' }} />
        {accounts.err && <Alert color="red">{accounts.err}</Alert>}
        <Card>
          <SimpleGrid cols={{ base: 1, sm: 3 }}>
            <DateInput label="Fecha" required value={day} onChange={setDay} valueFormat="DD/MM/YYYY" error={tried && !day ? 'Indique la fecha' : null} />
            <TextInput label="Glosa" required style={{ gridColumn: 'span 2' }} value={desc} onChange={(e) => setDesc(e.currentTarget.value)} maxLength={200} error={tried && !desc.trim() ? 'Indique la glosa' : null} />
          </SimpleGrid>
        </Card>
        <Card>
          <Table.ScrollContainer minWidth={620}>
            <Table highlightOnHover={false}>
              <Table.Thead><Table.Tr><Table.Th miw={260}>Cuenta</Table.Th><Table.Th w={160}>Debe</Table.Th><Table.Th w={160}>Haber</Table.Th><Table.Th w={40} /></Table.Tr></Table.Thead>
              <Table.Tbody>{lines.map((l, n) => <Table.Tr key={l.key} style={{ verticalAlign: 'top' }}>
                <Table.Td><Select aria-label={`Cuenta, línea ${n + 1}`} searchable placeholder="Buscar cuenta…" data={options} value={l.account || null} error={tried ? lineError(l) : null} onChange={(v) => set(l.key, { account: v ?? '' })} /></Table.Td>
                <Table.Td><NumberInput aria-label={`Debe, línea ${n + 1}`} value={l.debit} min={0} decimalScale={2} thousandSeparator="," hideControls onChange={(v) => set(l.key, { debit: v, credit: v === '' ? l.credit : '' })} /></Table.Td>
                <Table.Td><NumberInput aria-label={`Haber, línea ${n + 1}`} value={l.credit} min={0} decimalScale={2} thousandSeparator="," hideControls onChange={(v) => set(l.key, { credit: v, debit: v === '' ? l.debit : '' })} /></Table.Td>
                <Table.Td><ActionIcon variant="subtle" color="red" mt={6} disabled={lines.length <= 2} aria-label={`Quitar línea ${n + 1}`} onClick={() => setLines(lines.filter((x) => x.key !== l.key))}><IconTrash size={16} /></ActionIcon></Table.Td>
              </Table.Tr>)}</Table.Tbody>
              <Table.Tfoot><Table.Tr><Table.Th>Totales</Table.Th><Table.Th>{money(totalD / 100)}</Table.Th><Table.Th>{money(totalC / 100)}</Table.Th><Table.Th /></Table.Tr></Table.Tfoot>
            </Table>
          </Table.ScrollContainer>
          <Group justify="space-between" mt="md">
            <Button variant="light" leftSection={<IconPlus size={16} />} onClick={() => setLines([...lines, blank()])}>Agregar línea</Button>
            <Text size="sm" c={balanced ? 'teal' : 'red'}>{balanced ? 'Cuadra' : `Diferencia ${money(Math.abs(totalD - totalC) / 100)}`}</Text>
          </Group>
        </Card>
        <Group justify="flex-end">
          <Button variant="default" component={Link} to="/contabilidad/asientos">Cancelar</Button>
          <Button type="submit" loading={busy}>Registrar asiento</Button>
        </Group>
      </Stack>
    </form>
  )
}
