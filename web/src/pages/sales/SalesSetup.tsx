import { Alert, Button, Card, Group, Loader, Stack, Table, Text } from '@mantine/core'
import { SalesPerms, type SetupStatus } from '../../api/types'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'

const LABELS: Record<string, string> = {
  'tax.igv_rate': 'Tasa del IGV', 'sales.account.receivable': 'Cuenta por cobrar', 'sales.account.revenue_goods': 'Ingresos por mercaderías',
  'sales.account.revenue_services': 'Ingresos por servicios', 'sales.account.igv': 'IGV por pagar', 'sales.account.cogs': 'Costo de ventas',
  'sales.account.inventory': 'Existencias', 'sales.account.interest_income': 'Ingresos por intereses', 'sales.account.penalty_income': 'Ingresos por penalidades',
  'sales.boleta.id_threshold': 'Boleta que exige identificar al cliente (desde S/)',
}

export default function SalesSetup() {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const setup = useFetch<SetupStatus>('/api/sales/setup')
  const apply = () => void run(async () => { await api.request('/api/sales/setup/apply-defaults', { method: 'POST' }); await setup.reload() }, 'Valores aplicados.')

  return (
    <Stack>
      <PageHeader title="Configuración de ventas" back={{ to: '/ventas', label: 'Ventas' }} />
      {setup.err && <Alert color="red">{setup.err}</Alert>}
      {!setup.data ? !setup.err && <Loader /> : <>
        <Alert color={setup.data.complete ? 'teal' : 'yellow'}>{setup.data.complete ? 'Configuración completa.' : 'Falta configurar parámetros de ventas.'}</Alert>
        <Card>
          <Table.ScrollContainer minWidth={520}><Table>
            <Table.Thead><Table.Tr><Table.Th>Parámetro</Table.Th><Table.Th>Valor actual</Table.Th><Table.Th>Sugerido</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>{setup.data.items.map((i) => <Table.Tr key={i.key}>
              <Table.Td>{LABELS[i.key] ?? i.key}<Text size="xs" c="dimmed">{i.key}</Text></Table.Td><Table.Td>{i.currentValue ?? '—'}</Table.Td><Table.Td>{i.suggestedValue}</Table.Td>
            </Table.Tr>)}</Table.Tbody>
          </Table></Table.ScrollContainer>
          <Group justify="space-between" mt="md">
            <Text size="xs" c="dimmed">Los valores sugeridos no están validados por un contador.</Text>
            {can(SalesPerms.Setup) && !setup.data.complete && <Button onClick={apply} loading={busy}>Aplicar valores sugeridos</Button>}
          </Group>
        </Card>
      </>}
    </Stack>
  )
}
