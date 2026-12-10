/** Fecha de hoy en Perú (UTC−5, sin horario de verano), como yyyy-mm-dd. */
export const todayPe = (now: number = Date.now()) => new Date(now - 5 * 3600_000).toISOString().slice(0, 10)
