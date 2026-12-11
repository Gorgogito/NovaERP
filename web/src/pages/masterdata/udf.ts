import type { UdfDefinitionDto } from '../../api/types'

export type FieldValues = Record<string, unknown>

const blank = (v: unknown) => v === undefined || v === null || (typeof v === 'string' && !v.trim())

/** Solo viajan los campos activos con dato: el servidor rechaza los desconocidos y conserva los desactivados. */
export function toPayload(defs: UdfDefinitionDto[], values: FieldValues): FieldValues {
  const out: FieldValues = {}
  for (const d of defs) {
    const v = values[d.key]
    if (!blank(v)) out[d.key] = v
    else if (d.dataType === 'boolean' && d.required) out[d.key] = false
  }
  return out
}

/** Campos obligatorios sin completar (las casillas sin marcar valen «No»). */
export const missing = (defs: UdfDefinitionDto[], values: FieldValues) =>
  new Set(defs.filter((d) => d.required && d.dataType !== 'boolean' && blank(values[d.key])).map((d) => d.key))

export function display(d: UdfDefinitionDto, v: unknown): string {
  if (blank(v)) return '—'
  if (d.dataType === 'boolean') return v ? 'Sí' : 'No'
  if (d.dataType === 'date') return String(v).split('-').reverse().join('/')
  return String(v)
}
