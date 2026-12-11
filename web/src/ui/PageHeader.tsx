import type { ReactNode } from 'react'
import { Anchor, Group, Stack, Title } from '@mantine/core'
import { IconArrowLeft } from '@tabler/icons-react'
import { Link } from 'react-router'

export default function PageHeader({ title, back, badges, children }: { title: string; back?: { to: string; label: string }; badges?: ReactNode; children?: ReactNode }) {
  return (
    <Stack gap={4}>
      {back && <Anchor component={Link} to={back.to} size="sm"><Group gap={4}><IconArrowLeft size={14} />{back.label}</Group></Anchor>}
      <Group justify="space-between">
        <Group gap="sm"><Title order={2}>{title}</Title>{badges}</Group>
        <Group gap="xs">{children}</Group>
      </Group>
    </Stack>
  )
}
