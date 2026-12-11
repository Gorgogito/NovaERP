import { useState, type FormEvent } from 'react'
import { Alert, Button, Card, Checkbox, Fieldset, Group, NumberInput, Radio, Select, SimpleGrid, Stack, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { Link, useNavigate } from 'react-router'
import { type AccountDto, type AllocatableReceipt, type PartnerSummary } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { DETRACTION_OPTIONS } from '../../ui/detraction'
import { useAction, useFetch } from '../../ui/hooks'
import RecordSelect from '../../ui/RecordSelect'
import { partnerLabel, useRecords } from '../../ui/records'
import { date, money } from '../../ui/format'
import { EXPENSE_DOC } from './labels'

/** Gasto que no pasa por orden de compra. */
export default function ExpenseForm() {
  const { api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  const accounts = useFetch<AccountDto[]>('/api/accounting/accounts?onlyActive=true')
  const receipts = useFetch<AllocatableReceipt[]>('/api/purchasing/receipts')

  const [partnerId, setPartnerId] = useState<string | null>(null)
  const suppliers = useRecords<PartnerSummary>('/api/masterdata/partners', [partnerId])
  const [type, setType] = useState('01')
  const [series, setSeries] = useState('')
  const [number, setNumber] = useState('')
  const [issued, setIssued] = useState<string | null>(todayPe())
  const [account, setAccount] = useState('')
  const [description, setDescription] = useState('')
  const [amount, setAmount] = useState<number | string>('')
  const [taxed, setTaxed] = useState(true)
  const [suspended, setSuspended] = useState(false)
  const [detraction, setDetraction] = useState('')
  const [reference, setReference] = useState<number | string>('')
  const [freight, setFreight] = useState<string[]>([])
  const [basis, setBasis] = useState('value')
  const [tried, setTried] = useState(false)

  // Con una cuenta de costos vinculados (609) el gasto se suma al costo de la mercadería de las recepciones elegidas.
  const isFreight = account.startsWith('609')
  const credit = type === '01' || type === '14'
  const expenseAccounts = (accounts.data ?? []).filter((a) => a.isPosting && a.code.startsWith('6')).map((a) => ({ value: a.code, label: `${a.code} · ${a.name}` }))
  const invalid = !partnerId || !issued || !series || !number || !account || !description.trim() || !(Number(amount) > 0)
  const missing = (empty: boolean, text: string) => (tried && empty ? text : null)

  const submit = (e: FormEvent) => {
    e.preventDefault(); setTried(true)
    if (invalid) return
    void run(async () => {
      await api.request('/api/purchasing/expenses', { method: 'POST', body: {
        partnerId, docTypeCode: type, series, number, issueDate: issued, dueDate: null, postingDate: null, igv: null,
        accountCode: account, description, amount: Number(amount), taxed: credit && taxed, withholdingSuspended: type === '02' && suspended,
        detractionCode: type === '01' ? detraction || null : null, referenceValue: type === '01' && detraction === '027' && reference !== '' ? Number(reference) : null,
        freight: isFreight && freight.length ? { receiptIds: freight, basis } : null } })
      navigate('/compras/gastos')
    }, 'Gasto registrado.')
  }

  return (
    <form onSubmit={submit} noValidate>
      <Stack>
        <PageHeader title="Nuevo gasto" back={{ to: '/compras/gastos', label: 'Gastos' }} />
        {suppliers.err && <Alert color="red">{suppliers.err}</Alert>}
        <Card>
          <SimpleGrid cols={{ base: 1, sm: 2 }}>
            <RecordSelect label="Proveedor" placeholder="Buscar proveedor…" required path="/api/masterdata/partners?role=supplier&active=true" records={suppliers} format={partnerLabel} value={partnerId} onChange={setPartnerId} error={missing(!partnerId, 'Elija el proveedor')} />
            <Select label="Tipo de comprobante" value={type} allowDeselect={false} onChange={(v) => v && setType(v)} data={Object.entries(EXPENSE_DOC).map(([value, label]) => ({ value, label }))} />
            <TextInput label="Serie" value={series} onChange={(e) => setSeries(e.currentTarget.value.toUpperCase())} maxLength={4} required error={missing(!series, 'Indique la serie')} />
            <TextInput label="Número" inputMode="numeric" value={number} onChange={(e) => setNumber(e.currentTarget.value)} maxLength={8} required error={missing(!number, 'Indique el número')} />
            <DateInput label="Emisión" value={issued} onChange={setIssued} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required error={missing(!issued, 'Indique la fecha')} />
            {expenseAccounts.length > 0
              ? <Select label="Cuenta del gasto" placeholder="Buscar cuenta…" searchable required value={account || null} onChange={(v) => setAccount(v ?? '')} data={expenseAccounts} error={missing(!account, 'Elija la cuenta')} />
              // Sin permiso para ver el plan de cuentas se escribe el código.
              : <TextInput label="Cuenta del gasto" placeholder="Por ejemplo, 636" value={account} onChange={(e) => setAccount(e.currentTarget.value)} required error={missing(!account, 'Indique la cuenta')} />}
            <TextInput label="Descripción" value={description} onChange={(e) => setDescription(e.currentTarget.value)} maxLength={200} required error={missing(!description.trim(), 'Describa el gasto')} />
            <NumberInput label={credit ? 'Importe sin IGV' : 'Total del comprobante'} value={amount} onChange={setAmount} min={0} decimalScale={2} thousandSeparator="," hideControls required
              error={missing(!(Number(amount) > 0), 'Indique el importe')} />
          </SimpleGrid>
          <Group mt="md">
            {credit && <Checkbox label="Gravado con IGV" checked={taxed} onChange={(e) => setTaxed(e.currentTarget.checked)} />}
            {type === '02' && <Checkbox label="Tiene suspensión de retención" checked={suspended} onChange={(e) => setSuspended(e.currentTarget.checked)} />}
          </Group>
          {type === '01' && <SimpleGrid cols={{ base: 1, sm: 2 }} mt="md">
            <Select label="Detracción" placeholder="Sin detracción" clearable searchable value={detraction || null} onChange={(v) => setDetraction(v ?? '')} data={DETRACTION_OPTIONS} />
            {detraction === '027' && <NumberInput label="Valor referencial del servicio" value={reference} onChange={setReference} min={0} decimalScale={2} hideControls />}
          </SimpleGrid>}
        </Card>
        {isFreight && <Fieldset legend="Flete o seguro de compra: sumar al costo de estas recepciones">
          <Stack gap="xs">
            {(receipts.data ?? []).map((r) => <Checkbox key={r.id} label={`${r.number} · ${date(r.date)} · ${r.supplierName} · ${money(r.amount)}`} checked={freight.includes(r.id)}
              onChange={(e) => setFreight(e.currentTarget.checked ? [...freight, r.id] : freight.filter((x) => x !== r.id))} />)}
            {receipts.data?.length === 0 && <Text size="sm" c="dimmed">No hay recepciones.</Text>}
            <Radio.Group label="Repartir por" value={basis} onChange={setBasis}><Group mt={4}><Radio value="value" label="Valor" /><Radio value="quantity" label="Cantidad" /></Group></Radio.Group>
            <Text size="xs" c="dimmed">Sin marcar ninguna, queda solo como gasto en la 609. El flete de venta va a una cuenta 63.</Text>
          </Stack>
        </Fieldset>}
        <Group justify="flex-end">
          <Button variant="default" component={Link} to="/compras/gastos">Cancelar</Button>
          <Button type="submit" loading={busy}>Registrar gasto</Button>
        </Group>
      </Stack>
    </form>
  )
}
