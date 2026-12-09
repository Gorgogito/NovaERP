import { describe, expect, it } from 'vitest'
import { docError, isValidRuc } from './peruDocs'

describe('peruDocs', () => {
  it('RUC válidos (mismos casos que el servidor)', () => {
    for (const r of ['20512333797', '10054148289', '20100070970', '20100047218']) expect(isValidRuc(r)).toBe(true)
  })
  it('RUC inválidos', () => {
    for (const r of ['20512333798', '12345678901', '2051233379', '2051233379A', '']) expect(isValidRuc(r)).toBe(false)
  })
  it('docError por tipo', () => {
    expect(docError('6', '20512333797')).toBeNull()
    expect(docError('6', '20512333798')).not.toBeNull()
    expect(docError('1', '45678912')).toBeNull()
    expect(docError('1', '123')).not.toBeNull()
    expect(docError('0', '')).toBeNull()
    expect(docError('0', '1')).not.toBeNull()
  })
})
