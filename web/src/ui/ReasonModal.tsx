import { useState, type FormEvent } from 'react'
import { Button, Group, Modal, Stack, Text, TextInput } from '@mantine/core'

/** Pide el motivo de una anulación. Se cierra solo si la acción sale bien. */
export default function ReasonModal({ title, hint, onConfirm, onClose, busy }: { title: string; hint?: string; onConfirm: (reason: string) => Promise<boolean>; onClose: () => void; busy: boolean }) {
  const [reason, setReason] = useState('')
  const submit = (e: FormEvent) => { e.preventDefault(); void onConfirm(reason.trim()).then((ok) => { if (ok) onClose() }) }
  return (
    <Modal opened onClose={onClose} title={title}>
      <form onSubmit={submit}>
        <Stack>
          <TextInput label="Motivo" value={reason} onChange={(e) => setReason(e.currentTarget.value)} minLength={3} maxLength={200} required data-autofocus />
          {hint && <Text size="sm" c="dimmed">{hint}</Text>}
          <Group justify="flex-end">
            <Button variant="default" onClick={onClose}>Cancelar</Button>
            <Button type="submit" color="red" loading={busy}>Confirmar</Button>
          </Group>
        </Stack>
      </form>
    </Modal>
  )
}
