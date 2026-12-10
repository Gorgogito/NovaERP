import { describe, expect, it } from 'vitest'
import { todayPe } from './dates'

describe('todayPe', () => {
  it('a las 20:00 de Lima todavía es el mismo día aunque en UTC ya sea el siguiente', () => {
    expect(todayPe(Date.UTC(2026, 11, 11, 1, 0))).toBe('2026-12-10')
  })
})
