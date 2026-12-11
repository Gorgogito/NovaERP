import { useEffect, useState, type FormEvent } from 'react'
import { Alert, Button, Card, FileInput, Group, List, Select, Stack, Text, Textarea, TextInput, Title } from '@mantine/core'
import { notifications } from '@mantine/notifications'
import { Permissions, TAX_REGISTRIES, type TaxRegistryStatus } from '../../api/types'
import { useSession } from '../../session'
import { useAction } from '../../ui/hooks'
import { errorText } from '../../ui/format'

/** Padrones de SUNAT cargados por la empresa: excluyen de la retención o percepción a quienes figuran en ellos. */
export default function TaxRegistries() {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const [status, setStatus] = useState<TaxRegistryStatus>({ counts: [], matches: [] })
  const [kind, setKind] = useState('good_taxpayer')
  const [content, setContent] = useState('')
  const [ruc, setRuc] = useState('')
  const [searched, setSearched] = useState('')
  const [err, setErr] = useState<string | null>(null)

  const load = async (q = '') => setStatus(await api.request<TaxRegistryStatus>(`/api/tax-registry${q ? `?ruc=${encodeURIComponent(q)}` : ''}`))
  useEffect(() => { api.request<TaxRegistryStatus>('/api/tax-registry').then(setStatus).catch((x) => setErr(errorText(x))) }, [api])

  const upload = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const r = await api.request<{ imported: number; ignored: number }>(`/api/tax-registry/${kind}`, { method: 'POST', body: { content } })
    setContent(''); await load()
    notifications.show({ color: 'teal', message: `Padrón reemplazado: ${r.imported} contribuyentes (${r.ignored} líneas sin RUC ignoradas).` })
  }) }
  const search = (e: FormEvent) => { e.preventDefault(); void run(async () => { await load(ruc.trim()); setSearched(ruc.trim()) }) }

  return (
    <Card>
      <Stack>
        <Title order={4}>Padrones de SUNAT</Title>
        {err && <Alert color="red">{err}</Alert>}
        <Text size="sm" c="dimmed">Descargue los padrones del portal de SUNAT y cárguelos aquí; el sistema no los actualiza solo.</Text>
        <List size="sm">{Object.entries(TAX_REGISTRIES).map(([k, v]) => <List.Item key={k}>{v}: {status.counts.find((c) => c.kind === k)?.count ?? 0}</List.Item>)}</List>
        <form onSubmit={search}><Group align="flex-end">
          <TextInput label="Consultar un RUC" value={ruc} onChange={(e) => setRuc(e.currentTarget.value)} maxLength={11} required w={200} />
          <Button type="submit" variant="default" loading={busy}>Consultar</Button>
          {searched && <Text size="sm">{status.matches.length ? status.matches.map((m) => TAX_REGISTRIES[m.kind]).join(', ') : `${searched} no figura en los padrones cargados`}</Text>}
        </Group></form>
        {can(Permissions.SettingsManage) && <form onSubmit={upload}><Stack maw={640}>
          <Select label="Padrón" value={kind} allowDeselect={false} onChange={(v) => v && setKind(v)} data={Object.entries(TAX_REGISTRIES).map(([value, label]) => ({ value, label }))} />
          <FileInput label="Archivo del padrón" accept=".txt,.csv" clearable onChange={(f) => { if (f) void f.text().then(setContent) }} />
          <Textarea label="Contenido" placeholder="Una línea por contribuyente: RUC|Razón social|dd/mm/aaaa" value={content} onChange={(e) => setContent(e.currentTarget.value)} rows={5} required />
          <Text size="xs" c="dimmed">Cargar reemplaza todo el padrón elegido.</Text>
          <div><Button type="submit" loading={busy}>Reemplazar padrón</Button></div>
        </Stack></form>}
      </Stack>
    </Card>
  )
}
