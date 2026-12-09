const WEIGHTS = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2]
const PREFIXES = ['10', '15', '16', '17', '20']

/** Misma regla que el servidor (que es la que manda): 11 dígitos, prefijo conocido y verificador módulo 11. Solo para dar aviso inmediato en el formulario. */
export function isValidRuc(ruc: string): boolean {
  if (!/^\d{11}$/.test(ruc) || !PREFIXES.includes(ruc.slice(0, 2))) return false
  const sum = WEIGHTS.reduce((s, w, i) => s + w * Number(ruc[i]), 0)
  return Number(ruc[10]) === (11 - (sum % 11)) % 10
}

export function docError(type: string, number: string): string | null {
  const n = number.trim()
  switch (type) {
    case '0': return n ? 'Sin documento no lleva número.' : null
    case '6': return isValidRuc(n) ? null : 'RUC inválido.'
    case '1': return /^\d{8}$/.test(n) ? null : 'El DNI tiene 8 dígitos.'
    default: return /^[A-Za-z0-9]{5,15}$/.test(n) ? null : 'Documento inválido (5 a 15 caracteres).'
  }
}
