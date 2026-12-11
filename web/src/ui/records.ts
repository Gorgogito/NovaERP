import { useCallback, useEffect, useRef, useState } from 'react'
import type { ItemDto, PartnerSummary } from '../api/types'
import { useSession } from '../session'
import { errorText } from './format'

export const itemLabel = (i: ItemDto) => `${i.code} · ${i.name}`
export const partnerLabel = (p: PartnerSummary) => (p.docNumber ? `${p.legalName} · ${p.docNumber}` : p.legalName)

/**
 * Registros elegidos en un formulario (artículos, socios). Los que llegan de un documento ya guardado se piden por su id;
 * los que se eligen en un selector se recuerdan sin volver a pedirlos.
 */
export function useRecords<T extends { id: string }>(base: string, ids: (string | null | undefined)[]) {
  const { api } = useSession()
  const [known, setKnown] = useState<Record<string, T>>({})
  const [err, setErr] = useState<string | null>(null)
  const asked = useRef(new Set<string>())
  const missing = [...new Set(ids.filter((id): id is string => !!id && !known[id]))].join()

  const remember = useCallback((record: T) => setKnown((all) => ({ ...all, [record.id]: record })), [])
  useEffect(() => {
    for (const id of missing ? missing.split(',') : []) {
      if (asked.current.has(id)) continue
      asked.current.add(id)
      api.request<T>(`${base}/${id}`).then(remember, (x) => { asked.current.delete(id); setErr(errorText(x)) })
    }
  }, [api, base, missing, remember])

  const get = useCallback((id: string | null | undefined) => (id ? known[id] : undefined), [known])
  return { get, remember, err, loading: missing !== '' && !err }
}

export type Records<T extends { id: string }> = ReturnType<typeof useRecords<T>>
