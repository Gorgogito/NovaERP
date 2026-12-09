import { describe, expect, it } from 'vitest'
import { fmt, toCents } from './money'

describe('money', () => {
  it('toCents evita errores de coma flotante', () => {
    expect(toCents('0.1')).toBe(10)
    expect(toCents('1000.50')).toBe(100050)
    expect(toCents('')).toBe(0)
  })
  it('toCents rechaza formatos inválidos', () => {
    for (const bad of ['abc', '-5', '1.234', '1,5', '1.']) expect(toCents(bad)).toBeNull()
  })
  it('suma de 0.1 + 0.2 cuadra en céntimos', () => { expect(toCents('0.1')! + toCents('0.2')!).toBe(toCents('0.3')) })
  it('fmt usa 2 decimales', () => { expect(fmt(5)).toMatch(/5[.,]00$/) })
})
