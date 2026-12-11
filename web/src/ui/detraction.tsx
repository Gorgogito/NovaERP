import { Fieldset, Select, SimpleGrid, TextInput } from '@mantine/core'
import { DETRACTIONS } from '../api/types'

// [clave, etiqueta, tipo de campo]
const FIELDS: Record<string, [string, string, string][]> = {
  '004': [['vesselPlate', 'Matrícula de la embarcación', 'text'], ['vesselName', 'Nombre de la embarcación', 'text'], ['species', 'Especie vendida', 'text'],
    ['quantity', 'Cantidad (TM)', 'number'], ['unloadingPlace', 'Lugar de descarga', 'text'], ['unloadingDate', 'Fecha de descarga', 'date']],
  '027': [['originUbigeo', 'Ubigeo de origen', 'text'], ['originAddress', 'Dirección de origen', 'text'], ['destinationUbigeo', 'Ubigeo de destino', 'text'],
    ['destinationAddress', 'Dirección de destino', 'text'], ['tripDetail', 'Detalle del viaje', 'text'], ['serviceReferenceValue', 'Valor referencial del servicio', 'number'],
    ['effectiveLoadReferenceValue', 'Valor referencial, carga efectiva', 'number'], ['nominalLoadReferenceValue', 'Valor referencial, carga útil', 'number']],
}

/** Datos adicionales del comprobante que piden los códigos 004 y 027, listos para la API. */
export function detractionExtra(code: string, values: Record<string, string>) {
  const fields = FIELDS[code]
  if (!fields) return {}
  const data = Object.fromEntries(fields.map(([k, , type]) => [k, type === 'number' ? Number(values[k] ?? 0) : (values[k] ?? '').trim()]))
  return code === '004' ? { fishing: data } : { cargo: data }
}

export const DETRACTION_OPTIONS = Object.entries(DETRACTIONS).map(([group, codes]) => ({ group, items: Object.entries(codes).map(([value, label]) => ({ value, label: `${value} · ${label}` })) }))

export function DetractionFields({ code, onCode, values, onValues }: { code: string; onCode: (c: string) => void; values: Record<string, string>; onValues: (v: Record<string, string>) => void }) {
  return (
    <>
      <Select label="Detracción" placeholder="Sin detracción" clearable searchable value={code || null} onChange={(v) => onCode(v ?? '')} data={DETRACTION_OPTIONS} />
      {FIELDS[code] && <Fieldset legend={code === '004' ? 'Recursos hidrobiológicos' : 'Transporte de carga'}>
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          {FIELDS[code].map(([k, label, type]) => <TextInput key={k} label={label} type={type} step="any" value={values[k] ?? ''} onChange={(e) => onValues({ ...values, [k]: e.currentTarget.value })} />)}
        </SimpleGrid>
      </Fieldset>}
    </>
  )
}
