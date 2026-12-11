import { useState, type FormEvent } from 'react'
import { Alert, Button, Center, Paper, PasswordInput, Stack, Text, TextInput, Title } from '@mantine/core'
import { useSession } from '../session'
import { errorText } from '../ui/format'

export default function Login() {
  const { signIn, api } = useSession()
  const [tenant, setTenant] = useState(api.tenant ?? '')
  const [user, setUser] = useState('')
  const [pw, setPw] = useState('')
  const [err, setErr] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault(); setBusy(true); setErr(null)
    try { await signIn(tenant.trim().toLowerCase(), user.trim(), pw) }
    catch (x) { setErr(errorText(x)) }
    finally { setBusy(false) }
  }

  return (
    <Center mih="100vh" p="md" bg="var(--mantine-color-default-hover)">
      <Paper withBorder shadow="sm" p="xl" w="100%" maw={380}>
        <form onSubmit={submit}>
          <Stack>
            <div>
              <Title order={1} c="var(--mantine-primary-color-filled)">NovaERP</Title>
              <Text c="dimmed" size="sm">Ingrese a su empresa</Text>
            </div>
            <TextInput label="Empresa" value={tenant} onChange={(e) => setTenant(e.currentTarget.value)} required autoComplete="organization" />
            <TextInput label="Usuario" value={user} onChange={(e) => setUser(e.currentTarget.value)} required autoComplete="username" />
            <PasswordInput label="Contraseña" value={pw} onChange={(e) => setPw(e.currentTarget.value)} required autoComplete="current-password" />
            {err && <Alert color="red">{err}</Alert>}
            <Button type="submit" loading={busy} fullWidth>Ingresar</Button>
          </Stack>
        </form>
      </Paper>
    </Center>
  )
}
