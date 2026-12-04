import {
  ActionIcon,
  Anchor,
  AppShell,
  Avatar,
  Badge,
  Box,
  Burger,
  Button,
  Container,
  Divider,
  Group,
  Indicator,
  Menu,
  NavLink,
  SimpleGrid,
  Stack,
  Text,
  Tooltip,
  UnstyledButton,
  useComputedColorScheme,
  useMantineColorScheme,
} from "@mantine/core";
import { useDisclosure } from "@mantine/hooks";
import {
  IconChartBar,
  IconChevronDown,
  IconHistory,
  IconLogout,
  IconMoon,
  IconShieldLock,
  IconSun,
  IconUser,
  IconUsers,
} from "@tabler/icons-react";
import { Link, NavLink as RouterNavLink, Outlet, useLocation, useNavigate } from "react-router";
import { useLogout, useMe } from "../api/queries";
import { useFriends, useParties } from "../api/social";
import { GAMES, gameVars } from "../games/meta";
import { SITE } from "../legal/site";
import { useGameState } from "../realtime/useGame";
import { SocialBridge } from "./SocialBridge";
import { UsernameGate } from "./UsernamePicker";

const LINKS = [
  { to: "/leaderboard", label: "Leaderboard" },
  { to: "/games", label: "Games log" },
  { to: "/about", label: "About" },
  { to: "/contact", label: "Contact" },
];

/** Four pips on a brass tile: a die face, a game board and a "hub" at once. */
export function LogoMark({ size = 32 }: { size?: number }) {
  return (
    <svg viewBox="0 0 64 64" width={size} height={size} aria-hidden="true">
      <rect x="4" y="4" width="56" height="56" rx="16" fill="var(--mantine-color-brass-5)" />
      <circle cx="22" cy="22" r="6" fill="#1c2034" />
      <circle cx="42" cy="42" r="6" fill="#1c2034" />
      <circle cx="42" cy="22" r="6" fill="var(--mantine-color-coral-5)" />
      <circle cx="22" cy="42" r="6" fill="#fff" />
    </svg>
  );
}

function Logo() {
  return (
    <Anchor component={Link} to="/" underline="never" c="inherit" aria-label="PlayHub home">
      <Group gap={10} wrap="nowrap">
        <LogoMark />
        <Text className="brand-word" fz={24} lh={1}>
          PlayHub
        </Text>
      </Group>
    </Anchor>
  );
}

function ConnectionBadge() {
  const { status, room } = useGameState();
  const { data: me } = useMe();
  if (!me) return null;
  if (room && status === "connected") {
    return (
      <Badge component={Link} to={`/room/${room.code}`} variant="light" style={{ cursor: "pointer" }} leftSection={<span className="live-dot" />}>
        Room {room.code}
      </Badge>
    );
  }
  if (status === "reconnecting" || status === "connecting") return <Badge color="yellow" variant="light">Connecting…</Badge>;
  if (status === "disconnected") return <Badge color="red" variant="light">Offline</Badge>;
  return null;
}

/** Unread private messages + party messages + friend requests waiting for you. */
function useSocialCount(signedIn: boolean) {
  const { data: friends } = useFriends(signedIn);
  const { data: parties } = useParties(signedIn);
  if (!friends) return 0;
  return friends.incoming.length + friends.friends.reduce((n, f) => n + f.unread, 0) + (parties ?? []).reduce((n, p) => n + p.unread, 0);
}

function GamesMenu() {
  return (
    <Menu position="bottom-start" width={300} trigger="click-hover" openDelay={60} closeDelay={150}>
      <Menu.Target>
        <Button variant="subtle" color="gray" rightSection={<IconChevronDown size={14} />}>
          Games
        </Button>
      </Menu.Target>
      <Menu.Dropdown p={6}>
        {GAMES.map((g) => (
          <Menu.Item key={g.type} component={Link} to={`/play/${g.type}`} leftSection={<g.Glyph size={30} />} style={gameVars(g.color)} py={8}>
            <Group gap={6} wrap="nowrap">
              <Text fw={700} size="sm">
                {g.label}
              </Text>
              {g.ai && (
                <Badge size="xs" color="plum" variant="light">
                  AI
                </Badge>
              )}
            </Group>
            <Text size="xs" c="dimmed">
              {g.tagline}
            </Text>
          </Menu.Item>
        ))}
      </Menu.Dropdown>
    </Menu>
  );
}

export function AppLayout() {
  const [opened, { toggle, close }] = useDisclosure();
  const { data: me } = useMe();
  const logout = useLogout();
  const navigate = useNavigate();
  const location = useLocation();
  const { setColorScheme } = useMantineColorScheme();
  const scheme = useComputedColorScheme("light");
  const socialCount = useSocialCount(!!me);

  const userMenu = me ? (
    <Menu position="bottom-end" withArrow>
      <Menu.Target>
        <UnstyledButton aria-label="Account menu">
          <Avatar src={me.avatarUrl} alt={me.displayName} color="brass" radius="xl">
            {me.displayName.slice(0, 2).toUpperCase()}
          </Avatar>
        </UnstyledButton>
      </Menu.Target>
      <Menu.Dropdown>
        <Menu.Label>
          {me.displayName}
          {me.username && ` · @${me.username}`}
        </Menu.Label>
        <Menu.Item component={Link} to="/friends" leftSection={<IconUsers size={16} />}>
          Friends & parties
        </Menu.Item>
        <Menu.Item component={Link} to="/stats" leftSection={<IconChartBar size={16} />}>
          My stats
        </Menu.Item>
        <Menu.Item component={Link} to="/games?mine=1" leftSection={<IconHistory size={16} />}>
          My games
        </Menu.Item>
        <Menu.Item component={Link} to="/account" leftSection={<IconUser size={16} />}>
          Account & privacy
        </Menu.Item>
        {me.role === "Admin" && (
          <Menu.Item component={Link} to="/admin" leftSection={<IconShieldLock size={16} />}>
            Admin
          </Menu.Item>
        )}
        <Menu.Divider />
        <Menu.Item color="red" leftSection={<IconLogout size={16} />} onClick={() => logout.mutate(undefined, { onSuccess: () => navigate("/") })}>
          Sign out
        </Menu.Item>
      </Menu.Dropdown>
    </Menu>
  ) : (
    <Button component={Link} to={`/login?returnUrl=${encodeURIComponent(location.pathname)}`}>
      Sign in
    </Button>
  );

  return (
    <AppShell header={{ height: 68 }} navbar={{ width: 280, breakpoint: "lg", collapsed: { desktop: true, mobile: !opened } }} padding="md">
      {me && <SocialBridge meId={me.id} />}
      <UsernameGate />
      <AppShell.Header>
        <Container size="xl" h="100%">
          <Group h="100%" justify="space-between" wrap="nowrap">
            <Group gap="sm" wrap="nowrap">
              <Burger opened={opened} onClick={toggle} hiddenFrom="lg" size="sm" aria-label="Toggle navigation" />
              <Logo />
            </Group>
            <Group gap={2} visibleFrom="lg" wrap="nowrap">
              <GamesMenu />
              {me && (
                <Indicator label={socialCount} size={16} disabled={socialCount === 0} color="coral" offset={6}>
                  <Button component={RouterNavLink} to="/friends" variant="subtle" color="gray">
                    Friends
                  </Button>
                </Indicator>
              )}
              {LINKS.map((item) => (
                <Button key={item.to} component={RouterNavLink} to={item.to} variant="subtle" color="gray">
                  {item.label}
                </Button>
              ))}
            </Group>
            <Group gap="xs" wrap="nowrap">
              <ConnectionBadge />
              <Tooltip label={scheme === "dark" ? "Light mode" : "Dark mode"}>
                <ActionIcon variant="default" size="lg" aria-label="Toggle color scheme" onClick={() => setColorScheme(scheme === "dark" ? "light" : "dark")}>
                  {scheme === "dark" ? <IconSun size={18} /> : <IconMoon size={18} />}
                </ActionIcon>
              </Tooltip>
              {userMenu}
            </Group>
          </Group>
        </Container>
      </AppShell.Header>

      <AppShell.Navbar p="md">
        <Stack gap={2}>
          <Text size="xs" fw={700} c="dimmed" tt="uppercase" px="sm" pb={4}>
            Games
          </Text>
          {GAMES.map((g) => (
            <NavLink
              key={g.type}
              component={RouterNavLink}
              to={`/play/${g.type}`}
              label={g.label}
              description={g.tagline}
              leftSection={<g.Glyph size={28} />}
              style={gameVars(g.color)}
              onClick={close}
            />
          ))}
          <Divider my="sm" />
          {me && (
            <NavLink
              component={RouterNavLink}
              to="/friends"
              label="Friends & parties"
              leftSection={<IconUsers size={18} />}
              rightSection={
                socialCount > 0 ? (
                  <Badge color="coral" size="sm" circle>
                    {socialCount}
                  </Badge>
                ) : null
              }
              onClick={close}
            />
          )}
          {me && <NavLink component={RouterNavLink} to="/stats" label="My stats" leftSection={<IconChartBar size={18} />} onClick={close} />}
          {LINKS.map((item) => (
            <NavLink key={item.to} component={RouterNavLink} to={item.to} label={item.label} onClick={close} />
          ))}
        </Stack>
      </AppShell.Navbar>

      <AppShell.Main>
        <Container size="xl" px={0}>
          <Outlet />
        </Container>
        <Footer />
      </AppShell.Main>
    </AppShell>
  );
}

function Footer() {
  return (
    <Container size="xl" component="footer" mt={64} pt="xl" pb="lg" px={0}>
      <Divider mb="xl" color="var(--ph-line)" />
      <SimpleGrid cols={{ base: 2, sm: 4 }} spacing="xl">
        <Stack gap={8}>
          <Group gap={8}>
            <LogoMark size={26} />
            <Text className="brand-word" fz={20}>
              PlayHub
            </Text>
          </Group>
          <Text size="sm" c="dimmed" maw={260}>
            Game night in a browser tab. Built as a hands-on lab for real-time apps and language models.
          </Text>
        </Stack>
        <FooterColumn title="Play">
          {GAMES.map((g) => (
            <FooterLink key={g.type} to={`/play/${g.type}`}>
              {g.label}
            </FooterLink>
          ))}
        </FooterColumn>
        <FooterColumn title="Community">
          <FooterLink to="/friends">Friends & parties</FooterLink>
          <FooterLink to="/leaderboard">Leaderboard</FooterLink>
          <FooterLink to="/games">Games log</FooterLink>
          <FooterLink to="/about">About & AI</FooterLink>
          <FooterLink to="/contact">Contact</FooterLink>
          <Anchor href={`${SITE.portfolioUrl}/`} target="_blank" rel="noreferrer" size="sm" c="dimmed">
            The maker's portfolio ↗
          </Anchor>
        </FooterColumn>
        <FooterColumn title="Legal">
          <FooterLink to="/privacy">Privacy</FooterLink>
          <FooterLink to="/terms">Terms</FooterLink>
          <FooterLink to="/cookies">Cookies</FooterLink>
          <FooterLink to="/accessibility">Accessibility</FooterLink>
        </FooterColumn>
      </SimpleGrid>
      <Box mt="xl">
        <Text size="xs" c="dimmed">
          © {new Date().getFullYear()} {SITE.name}
        </Text>
      </Box>
    </Container>
  );
}

function FooterColumn({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <Stack gap={6}>
      <Text size="xs" fw={800} tt="uppercase" c="dimmed" style={{ letterSpacing: "0.08em" }}>
        {title}
      </Text>
      {children}
    </Stack>
  );
}

function FooterLink({ to, children }: { to: string; children: React.ReactNode }) {
  return (
    <Anchor component={Link} to={to} size="sm" c="dimmed">
      {children}
    </Anchor>
  );
}
