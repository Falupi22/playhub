import { Accordion, ActionIcon, Anchor, Badge, Group, Loader, Pagination, Stack, Text, Tooltip } from "@mantine/core";
import { IconTrash } from "@tabler/icons-react";
import { useState } from "react";
import { useDeleteContact, useInbox, useMarkContactRead } from "../api/social";

/** Messages sent through the Contact page. Opening one marks it read. */
export function Inbox() {
  const [page, setPage] = useState(1);
  const inbox = useInbox(page);
  const markRead = useMarkContactRead();
  const remove = useDeleteContact();

  if (inbox.isLoading) return <Loader />;
  const data = inbox.data;
  if (!data || data.total === 0) return <Text c="dimmed">No messages yet.</Text>;

  return (
    <Stack>
      <Text size="sm" c="dimmed">
        {data.total} messages · {data.unread} unread. Messages are deleted automatically after the retention period.
      </Text>
      <Accordion
        variant="separated"
        onChange={(id) => {
          const item = data.items.find((m) => String(m.id) === id);
          if (item && !item.read) markRead.mutate(item.id);
        }}
      >
        {data.items.map((m) => (
          <Accordion.Item key={m.id} value={String(m.id)}>
            <Accordion.Control>
              <Group justify="space-between" wrap="nowrap" pr="sm">
                <Stack gap={0} style={{ minWidth: 0 }}>
                  <Text fw={m.read ? 500 : 800} truncate>
                    {m.subject}
                  </Text>
                  <Text size="xs" c="dimmed" truncate>
                    {m.name} · {new Date(m.createdAt).toLocaleString()}
                  </Text>
                </Stack>
                <Group gap={4} wrap="nowrap">
                  {m.signedIn && (
                    <Badge size="xs" variant="light">
                      player
                    </Badge>
                  )}
                  {!m.read && (
                    <Badge size="xs" color="coral">
                      new
                    </Badge>
                  )}
                </Group>
              </Group>
            </Accordion.Control>
            <Accordion.Panel>
              <Stack gap="sm">
                <Text size="sm" style={{ whiteSpace: "pre-wrap", overflowWrap: "anywhere" }}>
                  {m.body}
                </Text>
                <Group justify="space-between">
                  <Anchor href={`mailto:${m.email}?subject=${encodeURIComponent(`Re: ${m.subject}`)}`} size="sm">
                    Reply to {m.email}
                  </Anchor>
                  <Tooltip label="Delete">
                    <ActionIcon color="red" variant="subtle" aria-label="Delete message" loading={remove.isPending && remove.variables === m.id} onClick={() => remove.mutate(m.id)}>
                      <IconTrash size={16} />
                    </ActionIcon>
                  </Tooltip>
                </Group>
              </Stack>
            </Accordion.Panel>
          </Accordion.Item>
        ))}
      </Accordion>
      {data.total > data.pageSize && <Pagination total={Math.ceil(data.total / data.pageSize)} value={page} onChange={setPage} />}
    </Stack>
  );
}
