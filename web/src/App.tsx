import { useEffect, useState } from 'react'
import { fetchApiStatus, type ApiStatus } from './apiStatus'

const labels: Record<ApiStatus, string> = {
  ready: 'API lista',
  degraded: 'API activa, base de datos no disponible',
  down: 'API sin respuesta',
}

export default function App() {
  const [status, setStatus] = useState<ApiStatus | null>(null)

  useEffect(() => {
    let cancelled = false
    fetchApiStatus().then((s) => { if (!cancelled) setStatus(s) })
    return () => { cancelled = true }
  }, [])

  return (
    <main style={{ fontFamily: 'system-ui, sans-serif', margin: '3rem auto', maxWidth: 640 }}>
      <h1>NovaERP</h1>
      <p>Estado del sistema: <strong>{status ? labels[status] : 'comprobando…'}</strong></p>
    </main>
  )
}
