import { Alert, Button, Card, Group, Loader, Stack, Table, Text } from '@mantine/core'
import type { SetupStatus } from '../api/types'
import { useSession } from '../session'
import PageHeader from './PageHeader'
import { useAction, useFetch } from './hooks'

interface Props { title: string; area: string; back: { to: string; label: string }; api: string; perm: string; labels: Record<string, string> }

/** Cuentas y parámetros que un área necesita para contabilizar. */
export default function SetupPage({ title, area, back, api: base, perm, labels }: Props) {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const setup = useFetch<SetupStatus>(`${base}/setup`)
  const apply = () => void run(async () => { await api.request(`${base}/setup/apply-defaults`, { method: 'POST' }); await setup.reload() }, 'Valores aplicados.')

  return (
    <Stack>
      <PageHeader title={title} back={back} />
      {setup.err && <Alert color="red">{setup.err}</Alert>}
      {!setup.data ? !setup.err && <Loader /> : <>
        <Alert color={setup.data.complete ? 'teal' : 'yellow'}>{setup.data.complete ? 'Configuración completa.' : `Falta configurar parámetros de ${area}.`}</Alert>
        <Card>
          <Table.ScrollContainer minWidth={520}><Table>
            <Table.Thead><Table.Tr><Table.Th>Parámetro</Table.Th><Table.Th>Valor actual</Table.Th><Table.Th>Sugerido</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>{setup.data.items.map((i) => <Table.Tr key={i.key}>
              <Table.Td>{labels[i.key] ?? i.key}<Text size="xs" c="dimmed">{i.key}</Text></Table.Td><Table.Td>{i.currentValue ?? '—'}</Table.Td><Table.Td>{i.suggestedValue}</Table.Td>
            </Table.Tr>)}</Table.Tbody>
          </Table></Table.ScrollContainer>
          <Group justify="space-between" mt="md">
            <Text size="xs" c="dimmed">Los valores sugeridos no están validados por un contador.</Text>
            {can(perm) && !setup.data.complete && <Button onClick={apply} loading={busy}>Aplicar valores sugeridos</Button>}
          </Group>
        </Card>
      </>}
    </Stack>
  )
}
