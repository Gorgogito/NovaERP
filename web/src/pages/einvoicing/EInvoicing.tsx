import { useEffect, useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Group, Select, SimpleGrid, Stack, Text, TextInput, Title } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { notifications } from '@mantine/notifications'
import { EInvPerms, EDOC_STATUS, BATCH_STATUS, DOC_NAME, type BatchInfo, type ElectronicDoc, type IssuerDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { date, errorText } from '../../ui/format'

const NONE: never[] = []
const save = (blob: Blob, name: string) => {
  const url = URL.createObjectURL(blob); const a = document.createElement('a')
  a.href = url; a.download = name; a.click(); URL.revokeObjectURL(url)
}
const info = (message: string) => notifications.show({ color: 'blue', message })
const statusColor = (s: string) => (s === 'accepted' ? 'teal' : s === 'rejected' || s === 'send_error' ? 'red' : s === 'pending' ? 'yellow' : 'gray')

export default function EInvoicing() {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const [filter, setFilter] = useState<string | null>(null)
  const docs = useFetch<ElectronicDoc[]>(`/api/einvoicing/documents?take=100${filter ? `&status=${filter}` : ''}`)
  const batches = useFetch<BatchInfo[]>('/api/einvoicing/batches?take=50')
  const [day, setDay] = useState<string | null>(todayPe())
  const [excluding, setExcluding] = useState<ElectronicDoc | null>(null)
  const send = can(EInvPerms.Send)

  const sendOne = (d: ElectronicDoc) => void run(async () => { await api.request(`/api/einvoicing/documents/${d.id}/send`, { method: 'POST' }); await docs.reload() }, 'Comprobante enviado.')
  const sendAll = () => void run(async () => {
    const r = await api.request<ElectronicDoc[]>('/api/einvoicing/documents/send-pending', { method: 'POST' }); await docs.reload(); info(`Se procesaron ${r.length} comprobantes.`)
  })
  const summarize = () => { if (!day) return; void run(async () => { await api.request('/api/einvoicing/summaries', { method: 'POST', body: { date: day } }); await Promise.all([batches.reload(), docs.reload()]) }, 'Resumen generado y enviado.') }
  const process = (b: BatchInfo) => void run(async () => { await api.request(`/api/einvoicing/batches/${b.id}/process`, { method: 'POST' }); await Promise.all([batches.reload(), docs.reload()]) }, b.status === 'sent' ? 'Consulta realizada.' : 'Reintento realizado.')
  const fetchFile = (path: string, name: string, missing: string) => void run(async () => {
    const blob = await api.download(path)
    if (!blob) { info(missing); return }
    save(blob, name)
  })

  const docColumns: Column<ElectronicDoc>[] = [
    { key: 'type', header: 'Tipo', value: (d) => DOC_NAME[d.docTypeCode] ?? d.docTypeCode },
    { key: 'number', header: 'Número', value: (d) => d.number, nowrap: true },
    { key: 'status', header: 'Estado', value: (d) => (d.voidedAt ? 'Anulado' : d.voidPending ? 'Anulación en curso' : EDOC_STATUS[d.status] ?? d.status),
      render: (d) => <Badge variant="light" color={d.voidedAt ? 'gray' : statusColor(d.status)}>{d.voidedAt ? 'Anulado' : d.voidPending ? 'Anulación en curso' : EDOC_STATUS[d.status] ?? d.status}</Badge> },
    { key: 'response', header: 'Respuesta', value: (d) => (d.responseCode ? `${d.responseCode}: ${d.responseDescription ?? ''}` : d.lastError ?? '') },
    { key: 'attempts', header: 'Intentos', value: (d) => d.attempts, numeric: true },
    { key: 'actions', header: '', value: () => '', render: (d) => <Group gap={4} wrap="nowrap">
      {send && d.delivery === 'direct' && (d.status === 'pending' || d.status === 'send_error') && <Button size="compact-sm" variant="default" loading={busy} onClick={() => sendOne(d)}>Enviar</Button>}
      {send && d.delivery === 'summary' && d.status === 'pending' && d.lastError?.startsWith('El envío fue rechazado') && <Button size="compact-sm" variant="default" color="red" onClick={() => setExcluding(d)}>Excluir del resumen</Button>}
      <Button size="compact-sm" variant="default" onClick={() => fetchFile(`/api/einvoicing/documents/${d.id}/xml`, `${d.docTypeCode}-${d.number}.xml`, 'No hay archivo.')}>XML</Button>
      {d.status !== 'pending' && d.status !== 'send_error' && <Button size="compact-sm" variant="default" onClick={() => fetchFile(`/api/einvoicing/documents/${d.id}/cdr`, `${d.docTypeCode}-${d.number}.zip`, 'Todavía no hay constancia de recepción.')}>CDR</Button>}
    </Group> },
  ]
  const batchColumns: Column<BatchInfo>[] = [
    { key: 'code', header: 'Identificador', value: (b) => b.code, nowrap: true },
    { key: 'date', header: 'Fecha de emisión', value: (b) => b.referenceDate, nowrap: true, render: (b) => date(b.referenceDate) },
    { key: 'docs', header: 'Docs.', value: (b) => b.documents, numeric: true },
    { key: 'status', header: 'Estado', value: (b) => BATCH_STATUS[b.status] ?? b.status, render: (b) => <Badge variant="light" color={statusColor(b.status)}>{BATCH_STATUS[b.status] ?? b.status}</Badge> },
    { key: 'response', header: 'Respuesta', value: (b) => (b.responseCode ? `${b.responseCode}: ${b.responseDescription ?? ''}` : b.lastError ?? '') },
    { key: 'actions', header: '', value: () => '', render: (b) => <Group gap={4} wrap="nowrap">
      {send && ['pending', 'sent', 'send_error'].includes(b.status) && <Button size="compact-sm" variant="default" loading={busy} onClick={() => process(b)}>{b.status === 'sent' ? 'Consultar' : 'Reintentar'}</Button>}
      <Button size="compact-sm" variant="default" onClick={() => fetchFile(`/api/einvoicing/batches/${b.id}/xml`, `${b.code}.xml`, 'No hay archivo.')}>XML</Button>
      {(b.status === 'accepted' || b.status === 'rejected') && <Button size="compact-sm" variant="default" onClick={() => fetchFile(`/api/einvoicing/batches/${b.id}/cdr`, `${b.code}.zip`, 'Todavía no hay constancia de recepción.')}>CDR</Button>}
    </Group> },
  ]

  return (
    <Stack>
      <PageHeader title="Facturación electrónica" />
      <Alert color="yellow" variant="light">Ambiente de pruebas: los envíos van a un emulador del OSE (SIMULACION). No son comprobantes válidos ante SUNAT.</Alert>
      {(docs.err ?? batches.err) && <Alert color="red">{docs.err ?? batches.err}</Alert>}
      <IssuerCard />
      <Card>
        <Stack>
          <Title order={4}>Comprobantes</Title>
          <DataTable data={docs.data ?? NONE} columns={docColumns} rowKey={(d) => d.id} loading={docs.loading} empty="No hay comprobantes."
            toolbar={<Group gap="xs">
              <Select placeholder="Todos los estados" aria-label="Filtrar por estado" clearable value={filter} onChange={setFilter} data={Object.entries(EDOC_STATUS).map(([value, label]) => ({ value, label }))} w={190} />
              {send && <Button variant="default" loading={busy} onClick={sendAll}>Enviar pendientes</Button>}
            </Group>} />
          {docs.data?.some((d) => d.status === 'rejected') && <Text size="xs" c="dimmed">Un comprobante rechazado no se reenvía ni admite notas: ábralo en «Ventas» para reemitirlo o revertir sus efectos.</Text>}
        </Stack>
      </Card>
      <Card>
        <Stack>
          <Title order={4}>Resúmenes diarios y bajas</Title>
          <Text size="sm" c="dimmed">Las boletas y sus notas se informan juntas, por fecha de emisión (RC). Las bajas de facturas se comunican aparte (RA) y las reversiones de retenciones y percepciones, en su resumen (RR).</Text>
          {send && <Group align="flex-end">
            <DateInput label="Fecha de emisión de las boletas" value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" w={230} />
            <Button loading={busy} onClick={summarize}>Generar y enviar resumen</Button>
          </Group>}
          <DataTable data={batches.data ?? NONE} columns={batchColumns} rowKey={(b) => b.id} loading={batches.loading} empty="Aún no hay resúmenes." />
        </Stack>
      </Card>
      {excluding && <ReasonModal title={`Excluir ${excluding.number} del resumen`} busy={busy} onClose={() => setExcluding(null)}
        hint={`Use esto solo si ${excluding.number} tiene un dato que hace rechazar el resumen. Quedará como rechazada y su número no se vuelve a usar.`}
        onConfirm={(reason) => run(async () => {
          await api.request(`/api/einvoicing/documents/${excluding.id}/exclude`, { method: 'POST', body: { reason } }); await docs.reload()
          info(`${excluding.number} quedó como rechazada: ábrala en «Ventas» para reemitirla o revertir sus efectos.`)
        })} />}
    </Stack>
  )
}

function IssuerCard() {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const [issuer, setIssuer] = useState<IssuerDto>({ ruc: '', legalName: '', tradeName: '', address: '', detractionAccount: '' })
  const [saved, setSaved] = useState<boolean | null>(null)
  const [err, setErr] = useState<string | null>(null)
  const edit = can(EInvPerms.Setup)

  useEffect(() => {
    api.request<IssuerDto | undefined>('/api/einvoicing/issuer')
      .then((i) => { if (i) setIssuer({ ...i, tradeName: i.tradeName ?? '', address: i.address ?? '', detractionAccount: i.detractionAccount ?? '' }); setSaved(!!i) })
      .catch((x) => setErr(errorText(x)))
  }, [api])

  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/einvoicing/issuer', { method: 'PUT', body: { ...issuer, tradeName: issuer.tradeName || null, address: issuer.address || null, detractionAccount: issuer.detractionAccount || null } }); setSaved(true)
  }, 'Datos del emisor guardados.') }
  const set = (p: Partial<IssuerDto>) => setIssuer({ ...issuer, ...p })

  return (
    <Card>
      <form onSubmit={submit}><Stack>
        <Group gap="sm"><Title order={4}>Datos del emisor</Title>{saved === false && <Badge color="red" variant="light">Faltan: sin ellos no se puede facturar</Badge>}</Group>
        {err && <Alert color="red">{err}</Alert>}
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          <TextInput label="RUC" value={issuer.ruc} onChange={(e) => set({ ruc: e.currentTarget.value })} maxLength={11} required disabled={!edit} />
          <TextInput label="Razón social" value={issuer.legalName} onChange={(e) => set({ legalName: e.currentTarget.value })} required disabled={!edit} />
          <TextInput label="Nombre comercial" value={issuer.tradeName ?? ''} onChange={(e) => set({ tradeName: e.currentTarget.value })} disabled={!edit} />
          <TextInput label="Domicilio fiscal" value={issuer.address ?? ''} onChange={(e) => set({ address: e.currentTarget.value })} disabled={!edit} />
          <TextInput label="Cuenta de detracciones" description="Banco de la Nación" value={issuer.detractionAccount ?? ''} onChange={(e) => set({ detractionAccount: e.currentTarget.value })} maxLength={20} disabled={!edit} />
        </SimpleGrid>
        {edit && <div><Button type="submit" loading={busy}>Guardar</Button></div>}
      </Stack></form>
    </Card>
  )
}
