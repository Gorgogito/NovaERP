/** Formato de importes (es-PE, 2 decimales). Los importes llegan de la API como número exacto a 2 decimales. */
export const fmt = (n: number) => n.toLocaleString('es-PE', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
/** Convierte texto de un input a céntimos enteros para sumar sin errores de coma flotante; null si no es válido. */
export function toCents(text: string): number | null {
  const t = text.trim()
  if (t === '') return 0
  if (!/^\d+(\.\d{1,2})?$/.test(t)) return null
  return Math.round(Number(t) * 100)
}
