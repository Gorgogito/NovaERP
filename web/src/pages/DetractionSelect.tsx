import { DETRACTIONS } from '../api/types'

export default function DetractionSelect({ value, onChange }: { value: string; onChange: (code: string) => void }) {
  return (
    <select value={value} onChange={(e) => onChange(e.target.value)} aria-label="Detracción" style={{ maxWidth: 240 }}>
      <option value="">Sin detracción</option>
      {Object.entries(DETRACTIONS).map(([group, codes]) => <optgroup key={group} label={group}>
        {Object.entries(codes).map(([k, v]) => <option key={k} value={k}>{k} · {v}</option>)}
      </optgroup>)}
    </select>
  )
}
