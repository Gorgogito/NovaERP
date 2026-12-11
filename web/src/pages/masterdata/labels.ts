export const DOC_TYPES = [
  { value: '6', label: 'RUC' }, { value: '1', label: 'DNI' }, { value: '4', label: 'Carné de extranjería' },
  { value: '7', label: 'Pasaporte' }, { value: 'A', label: 'Cédula diplomática' }, { value: '0', label: 'Sin documento' },
]
export const docTypeName = (v: string) => DOC_TYPES.find((d) => d.value === v)?.label ?? v

export const ITEM_KINDS = [{ value: 'inventory', label: 'Inventariable' }, { value: 'service', label: 'Servicio' }, { value: 'non_inventory', label: 'No inventariable' }]
export const TAX = [{ value: 'taxed', label: 'Gravado con IGV' }, { value: 'exempt', label: 'Exonerado' }, { value: 'unaffected', label: 'Inafecto' }]
export const EXISTENCE_TYPES = [
  { value: '01', label: 'Mercadería' }, { value: '02', label: 'Producto terminado' }, { value: '03', label: 'Materia prima' },
  { value: '04', label: 'Envases' }, { value: '05', label: 'Suministros' }, { value: '99', label: 'Otros' },
]
export const kindName = (v: string) => ITEM_KINDS.find((d) => d.value === v)?.label ?? v
export const taxName = (v: string) => TAX.find((d) => d.value === v)?.label ?? v

/** El servidor devuelve como máximo esta cantidad por consulta. */
export const LIST_LIMIT = 200
