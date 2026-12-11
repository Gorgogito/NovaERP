import { Card, Checkbox, NumberInput, Select, SimpleGrid, TextInput, Title } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import type { UdfDefinitionDto } from '../../api/types'
import type { FieldValues } from './udf'

interface Props { defs: UdfDefinitionDto[]; values: FieldValues; onChange: (values: FieldValues) => void; invalid: Set<string> }

export default function CustomFields({ defs, values, onChange, invalid }: Props) {
  if (defs.length === 0) return null
  const set = (key: string, v: unknown) => onChange({ ...values, [key]: v })
  return (
    <Card>
      <Title order={4} mb="sm">Datos adicionales</Title>
      <SimpleGrid cols={{ base: 1, sm: 2 }}>
        {defs.map((d) => {
          const common = { label: d.label, required: d.required, error: invalid.has(d.key) ? 'Obligatorio' : null }
          const v = values[d.key]
          switch (d.dataType) {
            case 'number': return <NumberInput key={d.key} {...common} value={typeof v === 'number' || typeof v === 'string' ? v : ''} onChange={(x) => set(d.key, x)} hideControls />
            case 'date': return <DateInput key={d.key} {...common} value={typeof v === 'string' && v ? v : null} onChange={(x) => set(d.key, x)} valueFormat="DD/MM/YYYY" clearable />
            case 'boolean': return <Checkbox key={d.key} label={d.label} checked={v === true} onChange={(e) => set(d.key, e.currentTarget.checked)} mt="lg" />
            case 'list': return <Select key={d.key} {...common} value={typeof v === 'string' && v ? v : null} data={d.options ?? []} onChange={(x) => set(d.key, x)} clearable />
            default: return <TextInput key={d.key} {...common} value={typeof v === 'string' ? v : ''} onChange={(e) => set(d.key, e.currentTarget.value)} />
          }
        })}
      </SimpleGrid>
    </Card>
  )
}
