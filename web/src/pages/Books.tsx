import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { todayPe } from '../dates'
import { BooksPerms, type BookFile, type BookPreview } from '../api/types'

const BOOKS: Record<string, string> = { '5.1': 'PLE 5.1 Libro Diario', '6.1': 'PLE 6.1 Libro Mayor', '5.3': 'PLE 5.3 Plan contable', '12.1': 'PLE 12.1 Inventario en unidades', '13.1': 'PLE 13.1 Inventario valorizado', rvie: 'SIRE: registro de ventas (RVIE)', rce: 'SIRE: registro de compras (RCE)' }

/** Libros electrónicos: revisar, generar, descargar y anotar la constancia de presentación. */
export default function Books() {
  const { api, can } = useSession()
  const files = useLoad<BookFile>('/api/books/files')
  const [book, setBook] = useState('5.1')
  const [period, setPeriod] = useState(todayPe().slice(0, 7))
  const [preview, setPreview] = useState<BookPreview | null>(null)
  const body = () => ({ book, year: Number(period.slice(0, 4)), month: Number(period.slice(5, 7)) })
  const review = (e: FormEvent) => { e.preventDefault(); setPreview(null); void files.act(async () => setPreview(await api.request<BookPreview>('/api/books/preview', { method: 'POST', body: body() }))) }
  const generate = () => void files.act(async () => { await api.request('/api/books/files', { method: 'POST', body: body() }); setPreview(null) })
  const download = (f: BookFile) => void files.act(async () => {
    const blob = await api.download(`/api/books/files/${f.id}`)
    if (!blob) return
    const url = URL.createObjectURL(blob)
    const a = document.createElement('a')
    a.href = url; a.download = f.fileName; a.click()
    URL.revokeObjectURL(url)
  })
  const [receipts, setReceipts] = useState<Record<string, string>>({})

  return (
    <div>
      <h2>Libros electrónicos</h2>
      <p>Valide cada archivo con el programa de SUNAT antes de presentarlo y revíselo con su contador.</p>
      <Err msg={files.err} />
      <form onSubmit={review} style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
        <select value={book} onChange={(e) => { setBook(e.target.value); setPreview(null) }} aria-label="Libro">{Object.entries(BOOKS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
        <input type="month" value={period} onChange={(e) => { setPeriod(e.target.value); setPreview(null) }} required aria-label="Periodo" />
        <button>Revisar</button>
      </form>
      {preview && <div style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0' }}>
        <p><strong>{preview.fileName}</strong> · {preview.rows} fila(s)</p>
        {preview.blockers.length > 0 && <><p style={{ color: '#b00020' }}>No se puede generar:</p><ul>{preview.blockers.map((x) => <li key={x}>{x}</li>)}</ul></>}
        {preview.warnings.length > 0 && <ul>{preview.warnings.map((x) => <li key={x}>{x}</li>)}</ul>}
        {can(BooksPerms.Generate) && preview.blockers.length === 0 && <button onClick={generate}>Generar archivo</button>}
      </div>}
      <h3>Archivos generados</h3>
      <table><thead><tr><th>Periodo</th><th>Archivo</th><th>Filas</th><th>Presentación</th></tr></thead>
        <tbody>{files.data.map((f) => <tr key={f.id}><td>{f.year}-{String(f.month).padStart(2, '0')}</td><td><button onClick={() => download(f)}>{f.fileName}</button></td><td>{f.rows}</td>
          <td>{f.submittedAt ? `Constancia ${f.receipt}` : can(BooksPerms.Generate) && <form onSubmit={(e) => { e.preventDefault(); void files.act(() => api.request(`/api/books/files/${f.id}/submit`, { method: 'POST', body: { receipt: receipts[f.id] } })) }} style={{ display: 'flex', gap: 6 }}>
            <input placeholder="N.º de constancia" value={receipts[f.id] ?? ''} onChange={(e) => setReceipts({ ...receipts, [f.id]: e.target.value })} required aria-label={`Constancia de ${f.fileName}`} /><button>Marcar presentado</button></form>}</td></tr>)}</tbody></table>
    </div>
  )
}
