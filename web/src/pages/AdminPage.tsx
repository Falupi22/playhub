import { Badge, Button, Card, Group, Modal, Pagination, SimpleGrid, Stack, Switch, Table, Tabs, Text, TextInput, Textarea, Title } from "@mantine/core";
import { useDebouncedValue } from "@mantine/hooks";
import { notifications } from "@mantine/notifications";
import { IconSearch } from "@tabler/icons-react";
import { useState } from "react";
import { useAdminOverview, useAdminUsers, useAudit, useBan } from "../api/queries";
import type { AdminUser } from "../api/types";
import { AiLab } from "./AiLab";
import { Inbox } from "./AdminInbox";

function Overview() {
  const { data } = useAdminOverview();
  const items = [
    ["Players", data?.users],
    ["Banned", data?.bannedUsers],
    ["Games played", data?.gamesPlayed],
    ["Open rooms", data?.openRooms],
    ["Live connections", data?.liveConnections],
  ] as const;
  return (
    <SimpleGrid cols={{ base: 2, sm: 3, md: 5 }}>
      {items.map(([label, value]) => (
        <Card key={label} padding="md">
          <Text size="xs" c="dimmed" tt="uppercase" fw={700}>
            {label}
          </Text>
          <Text fw={800} size="xl">
            {value ?? "–"}
          </Text>
        </Card>
      ))}
    </SimpleGrid>
  );
}

function Users() {
  const [search, setSearch] = useState("");
  const [debounced] = useDebouncedValue(search, 300);
  const [bannedOnly, setBannedOnly] = useState(false);
  const [page, setPage] = useState(1);
  const { data } = useAdminUsers(debounced, bannedOnly, page);
  const ban = useBan();
  const [target, setTarget] = useState<AdminUser | null>(null);
  const [reason, setReason] = useState("");

  const toggle = (user: AdminUser, doBan: boolean, why?: string) =>
    ban.mutate(
      { id: user.id, ban: doBan, reason: why },
      {
        onSuccess: () => {
          notifications.show({ color: "green", message: `${user.displayName} ${doBan ? "banned" : "unbanned"}.` });
          setTarget(null);
        },
        onError: (e) => notifications.show({ color: "red", message: e.message }),
      },
    );

  return (
    <Stack>
      <Group>
        <TextInput
          placeholder="Search name or email"
          leftSection={<IconSearch size={16} />}
          value={search}
          onChange={(e) => {
            setSearch(e.currentTarget.value);
            setPage(1);
          }}
          aria-label="Search users"
          style={{ flex: 1 }}
        />
        <Switch label="Banned only" checked={bannedOnly} onChange={(e) => setBannedOnly(e.currentTarget.checked)} />
      </Group>
      <Card padding={0}>
        <Table.ScrollContainer minWidth={640}>
          <Table verticalSpacing="sm" highlightOnHover>
            <Table.Thead>
              <Table.Tr>
                <Table.Th>Player</Table.Th>
                <Table.Th>Last seen</Table.Th>
                <Table.Th ta="right">Games</Table.Th>
                <Table.Th>Status</Table.Th>
                <Table.Th />
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {data?.items.map((u) => (
                <Table.Tr key={u.id}>
                  <Table.Td>
                    <Text fw={600}>{u.displayName}</Text>
                    <Text size="xs" c="dimmed">
                      {u.email ?? "no email"}
                    </Text>
                  </Table.Td>
                  <Table.Td>{new Date(u.lastSeenAt).toLocaleString()}</Table.Td>
                  <Table.Td ta="right">{u.gamesPlayed}</Table.Td>
                  <Table.Td>
                    {u.role === "Admin" && <Badge>Admin</Badge>}
                    {u.isBanned && (
                      <Badge color="red" title={u.banReason ?? undefined}>
                        Banned
                      </Badge>
                    )}
                  </Table.Td>
                  <Table.Td ta="right">
                    {u.role !== "Admin" &&
                      (u.isBanned ? (
                        <Button size="xs" variant="light" onClick={() => toggle(u, false)}>
                          Unban
                        </Button>
                      ) : (
                        <Button
                          size="xs"
                          color="red"
                          variant="light"
                          onClick={() => {
                            setReason("");
                            setTarget(u);
                          }}
                        >
                          Ban
                        </Button>
                      ))}
                  </Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      </Card>
      {data && data.total > data.pageSize && <Pagination total={Math.ceil(data.total / data.pageSize)} value={page} onChange={setPage} mx="auto" />}

      <Modal opened={!!target} onClose={() => setTarget(null)} title={`Ban ${target?.displayName ?? ""}`} centered>
        <Stack>
          <Text size="sm">They will be removed from their room and signed out right away.</Text>
          <Textarea label="Reason" description="Visible to admins in the audit log" value={reason} onChange={(e) => setReason(e.currentTarget.value)} maxLength={500} />
          <Button color="red" loading={ban.isPending} onClick={() => target && toggle(target, true, reason)}>
            Ban player
          </Button>
        </Stack>
      </Modal>
    </Stack>
  );
}

function Audit() {
  const { data } = useAudit();
  return (
    <Card padding={0}>
      <Table.ScrollContainer minWidth={560}>
        <Table verticalSpacing="xs">
          <Table.Thead>
            <Table.Tr>
              <Table.Th>When</Table.Th>
              <Table.Th>Action</Table.Th>
              <Table.Th>By</Table.Th>
              <Table.Th>Target</Table.Th>
              <Table.Th>Details</Table.Th>
            </Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            {data?.map((a) => (
              <Table.Tr key={a.id}>
                <Table.Td>{new Date(a.createdAt).toLocaleString()}</Table.Td>
                <Table.Td>
                  <Badge variant="light">{a.action}</Badge>
                </Table.Td>
                <Table.Td>{a.actor ?? "system"}</Table.Td>
                <Table.Td>{a.target ?? "–"}</Table.Td>
                <Table.Td>{a.details}</Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      </Table.ScrollContainer>
    </Card>
  );
}

export function AdminPage() {
  return (
    <Stack>
      <Title order={1}>Admin</Title>
      <Overview />
      <Tabs defaultValue="users">
        <Tabs.List>
          <Tabs.Tab value="users">Players</Tabs.Tab>
          <Tabs.Tab value="audit">Audit log</Tabs.Tab>
          <Tabs.Tab value="ai">AI lab</Tabs.Tab>
          <Tabs.Tab value="inbox">Inbox</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="users" pt="md">
          <Users />
        </Tabs.Panel>
        <Tabs.Panel value="audit" pt="md">
          <Audit />
        </Tabs.Panel>
        <Tabs.Panel value="ai" pt="md">
          <AiLab />
        </Tabs.Panel>
        <Tabs.Panel value="inbox" pt="md">
          <Inbox />
        </Tabs.Panel>
      </Tabs>
    </Stack>
  );
}
