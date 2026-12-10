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

export default function DetractionDetails({ code, values, onChange }: { code: string; values: Record<string, string>; onChange: (values: Record<string, string>) => void }) {
  if (!FIELDS[code]) return null
  return (
    <fieldset style={{ display: 'flex', gap: 8, flexWrap: 'wrap', width: '100%' }}>
      <legend>{code === '004' ? 'Recursos hidrobiológicos' : 'Transporte de carga'}</legend>
      {FIELDS[code].map(([k, label, type]) => <label key={k}>{label} <input type={type} step="any" value={values[k] ?? ''} onChange={(e) => onChange({ ...values, [k]: e.target.value })} /></label>)}
    </fieldset>
  )
}
