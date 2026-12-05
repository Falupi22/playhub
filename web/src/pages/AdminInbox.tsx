import { Accordion, ActionIcon, Alert, Anchor, Badge, Button, Code, Group, Loader, Pagination, Stack, Text, Tooltip } from "@mantine/core";
import { IconMail, IconMailOff, IconTrash } from "@tabler/icons-react";
import { useState } from "react";
import { ApiError } from "../api/http";
import { useContactEmail, useDeleteContact, useInbox, useMarkContactRead, useTestContactEmail } from "../api/social";

/** Whether new messages are also emailed, with a button that sends a test and shows Resend's answer. */
function EmailAlerts() {
  const status = useContactEmail();
  const test = useTestContactEmail();
  const s = status.data;
  if (!s) return null;
  const error = test.error instanceof ApiError ? test.error.message : test.error ? "The test didn't go through." : null;
  return (
    <Alert
      color={s.enabled ? (error ? "red" : "mint") : "yellow"}
      icon={s.enabled ? <IconMail size={18} /> : <IconMailOff size={18} />}
      title={s.enabled ? `Email alerts on: new messages go to ${s.to}` : "Email alerts are off"}
    >
      <Stack gap="xs">
        {s.enabled ? (
          <Text size="sm">
            Sent from <Code>{s.from}</Code> through Resend. With Resend's default sender, mail only reaches the address the Resend account was created with.
          </Text>
        ) : (
          <Text size="sm">
            Messages only appear here. To also get them by email, set {s.missing.map((m, i) => (
              <span key={m}>
                {i > 0 && " and "}
                <Code>{m}</Code>
              </span>
            ))}{" "}
            on the server (on Railway: the app service's Variables) and redeploy.
          </Text>
        )}
        {s.enabled && (
          <Group gap="sm">
            <Button size="xs" variant="light" loading={test.isPending} onClick={() => test.mutate()}>
              Send a test email
            </Button>
            {test.isSuccess && <Text size="sm" c="mint.7">Sent. Check {test.data.to}, including spam.</Text>}
          </Group>
        )}
        {error && (
          <Text size="sm" c="red.7">
            {error}
          </Text>
        )}
      </Stack>
    </Alert>
  );
}

/** Messages sent through the Contact page. Opening one marks it read. */
export function Inbox() {
  const [page, setPage] = useState(1);
  const inbox = useInbox(page);
  const markRead = useMarkContactRead();
  const remove = useDeleteContact();

  if (inbox.isLoading) return <Loader />;
  const data = inbox.data;
  if (!data || data.total === 0)
    return (
      <Stack>
        <EmailAlerts />
        <Text c="dimmed">No messages yet.</Text>
      </Stack>
    );

  return (
    <Stack>
      <EmailAlerts />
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
