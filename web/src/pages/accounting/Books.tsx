import { useState, type FormEvent } from 'react'
import { Alert, Button, Card, Group, List, Select, Stack, Text, TextInput, Title } from '@mantine/core'
import { MonthPickerInput } from '@mantine/dates'
import { IconDownload } from '@tabler/icons-react'
import { BooksPerms, type BookFile, type BookPreview } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'

const BOOKS: Record<string, string> = { '5.1': 'PLE 5.1 Libro Diario', '6.1': 'PLE 6.1 Libro Mayor', '5.3': 'PLE 5.3 Plan contable', '12.1': 'PLE 12.1 Inventario en unidades', '13.1': 'PLE 13.1 Inventario valorizado', rvie: 'SIRE: registro de ventas (RVIE)', rce: 'SIRE: registro de compras (RCE)' }
const NONE: never[] = []

/** Libros electrónicos: revisar, generar, descargar y anotar la constancia de presentación. */
export default function Books() {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const files = useFetch<BookFile[]>('/api/books/files')
  const [book, setBook] = useState('5.1')
  const [period, setPeriod] = useState<string | null>(`${todayPe().slice(0, 7)}-01`)
  const [preview, setPreview] = useState<BookPreview | null>(null)
  const [receipts, setReceipts] = useState<Record<string, string>>({})
  const generate_ = can(BooksPerms.Generate)
  const body = () => ({ book, year: Number(period!.slice(0, 4)), month: Number(period!.slice(5, 7)) })

  const review = (e: FormEvent) => { e.preventDefault(); if (!period) return; setPreview(null); void run(async () => setPreview(await api.request<BookPreview>('/api/books/preview', { method: 'POST', body: body() }))) }
  const generate = () => void run(async () => { await api.request('/api/books/files', { method: 'POST', body: body() }); setPreview(null); await files.reload() }, 'Archivo generado.')
  const download = (f: BookFile) => void run(async () => {
    const blob = await api.download(`/api/books/files/${f.id}`)
    if (!blob) return
    const url = URL.createObjectURL(blob)
    const a = document.createElement('a')
    a.href = url; a.download = f.fileName; a.click()
    URL.revokeObjectURL(url)
  })
  const submit = (f: BookFile) => void run(async () => { await api.request(`/api/books/files/${f.id}/submit`, { method: 'POST', body: { receipt: receipts[f.id] } }); await files.reload() }, 'Presentación anotada.')

  const columns: Column<BookFile>[] = [
    { key: 'period', header: 'Periodo', value: (f) => `${f.year}-${String(f.month).padStart(2, '0')}`, nowrap: true },
    { key: 'file', header: 'Archivo', value: (f) => f.fileName, render: (f) => <Button variant="subtle" size="compact-sm" leftSection={<IconDownload size={14} />} onClick={() => download(f)}>{f.fileName}</Button> },
    { key: 'rows', header: 'Filas', value: (f) => f.rows, numeric: true },
    { key: 'submitted', header: 'Presentación', value: (f) => f.receipt ?? '', sortable: false, render: (f) => f.submittedAt ? `Constancia ${f.receipt}`
      : generate_ && <form onSubmit={(e) => { e.preventDefault(); submit(f) }}><Group gap="xs" wrap="nowrap">
        <TextInput size="xs" placeholder="N.º de constancia" aria-label={`Constancia de ${f.fileName}`} value={receipts[f.id] ?? ''} onChange={(e) => setReceipts({ ...receipts, [f.id]: e.currentTarget.value })} required />
        <Button type="submit" size="compact-sm" variant="default" loading={busy}>Marcar presentado</Button></Group></form> },
  ]

  return (
    <Stack>
      <PageHeader title="Libros electrónicos" />
      <Text size="sm">Valide cada archivo con el programa de SUNAT antes de presentarlo y revíselo con su contador.</Text>
      {files.err && <Alert color="red">{files.err}</Alert>}
      <Card>
        <form onSubmit={review}><Group align="flex-end">
          <Select label="Libro" value={book} allowDeselect={false} onChange={(v) => { if (v) { setBook(v); setPreview(null) } }} data={Object.entries(BOOKS).map(([value, label]) => ({ value, label }))} w={300} />
          <MonthPickerInput label="Periodo" value={period} onChange={(v) => { setPeriod(v); setPreview(null) }} valueFormat="MM/YYYY" required w={150} />
          <Button type="submit" loading={busy}>Revisar</Button>
        </Group></form>
        {preview && <Stack gap="xs" mt="md">
          <Text><b>{preview.fileName}</b> · {preview.rows} fila(s)</Text>
          {preview.blockers.length > 0 && <Alert color="red" title="No se puede generar"><List size="sm">{preview.blockers.map((x) => <List.Item key={x}>{x}</List.Item>)}</List></Alert>}
          {preview.warnings.length > 0 && <Alert color="yellow" title="Advertencias"><List size="sm">{preview.warnings.map((x) => <List.Item key={x}>{x}</List.Item>)}</List></Alert>}
          {generate_ && preview.blockers.length === 0 && <div><Button onClick={generate} loading={busy}>Generar archivo</Button></div>}
        </Stack>}
      </Card>
      <Card>
        <Title order={4} mb="sm">Archivos generados</Title>
        <DataTable data={files.data ?? NONE} columns={columns} rowKey={(f) => f.id} loading={files.loading} empty="Aún no hay archivos generados." />
      </Card>
    </Stack>
  )
}
