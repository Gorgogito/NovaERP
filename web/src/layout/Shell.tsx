import type { ReactNode } from 'react'
import { ActionIcon, AppShell, Avatar, Burger, Button, Group, Kbd, Menu, NavLink, ScrollArea, Text, useComputedColorScheme, useMantineColorScheme } from '@mantine/core'
import { useDisclosure } from '@mantine/hooks'
import { Spotlight, spotlight } from '@mantine/spotlight'
import { IconLogout, IconMoon, IconSearch, IconSun } from '@tabler/icons-react'
import { Link, useLocation, useNavigate } from 'react-router'
import { PurPerms, SalesPerms } from '../api/types'
import { useSession } from '../session'
import { SECTIONS } from './nav'

export default function Shell({ children }: { children: ReactNode }) {
  const { me, can, signOut } = useSession()
  const [open, { toggle, close }] = useDisclosure()
  const { pathname } = useLocation()
  const navigate = useNavigate()
  const { setColorScheme } = useMantineColorScheme()
  const scheme = useComputedColorScheme('light')
  const sections = SECTIONS.map((s) => ({ ...s, pages: s.pages.filter((p) => can(p.perm)) })).filter((s) => s.path || s.pages.length > 0)
  // La página activa es la de ruta más larga que contiene la actual (un pedido abierto marca «Pedidos»).
  const active = sections.flatMap((s) => s.pages.map((p) => p.path)).filter((p) => pathname === p || pathname.startsWith(`${p}/`)).sort((a, b) => b.length - a.length)[0]

  const actions = [
    { id: 'home', label: 'Inicio', onClick: () => navigate('/') },
    ...(can(SalesPerms.Manage) ? [{ id: 'new-order', label: 'Nuevo pedido de venta', description: 'Ventas', onClick: () => navigate('/ventas/pedidos/nuevo') }] : []),
    ...(can(PurPerms.Manage) ? [{ id: 'new-purchase', label: 'Nueva orden de compra', description: 'Compras', onClick: () => navigate('/compras/ordenes/nueva') }] : []),
    ...sections.flatMap((s) => s.pages.map((p) => ({ id: p.path, label: p.label, description: s.label, onClick: () => navigate(p.path) }))),
  ]

  return (
    <AppShell header={{ height: 56 }} navbar={{ width: 250, breakpoint: 'sm', collapsed: { mobile: !open } }} padding="lg">
      <AppShell.Header>
        <Group h="100%" px="md" justify="space-between" wrap="nowrap">
          <Group gap="sm" wrap="nowrap">
            <Burger opened={open} onClick={toggle} hiddenFrom="sm" size="sm" aria-label="Menú" />
            <Text fw={800} size="lg" c="var(--mantine-primary-color-filled)">NovaERP</Text>
            <Text c="dimmed" size="sm" visibleFrom="xs">{me?.tenant}</Text>
          </Group>
          <Group gap="xs" wrap="nowrap">
            <Button variant="default" leftSection={<IconSearch size={16} />} rightSection={<Kbd size="xs">Ctrl K</Kbd>} onClick={spotlight.open} visibleFrom="md">Ir a…</Button>
            <ActionIcon variant="default" size="lg" onClick={spotlight.open} hiddenFrom="md" aria-label="Buscar"><IconSearch size={18} /></ActionIcon>
            <ActionIcon variant="default" size="lg" onClick={() => setColorScheme(scheme === 'dark' ? 'light' : 'dark')} aria-label="Cambiar entre tema claro y oscuro">
              {scheme === 'dark' ? <IconSun size={18} /> : <IconMoon size={18} />}
            </ActionIcon>
            <Menu position="bottom-end">
              <Menu.Target><ActionIcon variant="subtle" size="lg" radius="xl" aria-label="Cuenta"><Avatar size={32} color="indigo">{me?.displayName.slice(0, 1).toUpperCase()}</Avatar></ActionIcon></Menu.Target>
              <Menu.Dropdown>
                <Menu.Label>{me?.displayName}</Menu.Label>
                <Menu.Item leftSection={<IconLogout size={16} />} onClick={() => void signOut()}>Salir</Menu.Item>
              </Menu.Dropdown>
            </Menu>
          </Group>
        </Group>
      </AppShell.Header>
      <AppShell.Navbar p="xs">
        <AppShell.Section grow component={ScrollArea}>
          {sections.map((s) => s.path
            ? <NavLink key={s.label} component={Link} to={s.path} label={s.label} leftSection={<s.icon size={18} />} active={pathname === s.path} onClick={close} />
            : <NavLink key={`${s.label}-${s.pages.some((p) => p.path === active)}`} label={s.label} leftSection={<s.icon size={18} />} defaultOpened={s.pages.some((p) => p.path === active)} childrenOffset={30}>
              {s.pages.map((p) => <NavLink key={p.path} component={Link} to={p.path} label={p.label} active={p.path === active} onClick={close} />)}
            </NavLink>)}
        </AppShell.Section>
      </AppShell.Navbar>
      <AppShell.Main>{children}</AppShell.Main>
      <Spotlight actions={actions} nothingFound="Sin resultados" highlightQuery searchProps={{ placeholder: 'Buscar una pantalla o acción…', leftSection: <IconSearch size={18} /> }} />
    </AppShell>
  )
}
