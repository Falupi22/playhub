import { UsernameForm } from "../components/UsernamePicker";
import { Alert, Anchor, Button, Card, Group, Modal, Stack, Text, TextInput, Title } from "@mantine/core";
import { notifications } from "@mantine/notifications";
import { IconDownload, IconTrash } from "@tabler/icons-react";
import { useEffect, useState } from "react";
import { Link, useNavigate } from "react-router";
import { useDeleteAccount, useMe, useUpdateProfile } from "../api/queries";

export function AccountPage() {
  const { data: me } = useMe();
  const update = useUpdateProfile();
  const del = useDeleteAccount();
  const navigate = useNavigate();
  const [name, setName] = useState(me?.displayName ?? "");
  const [confirming, setConfirming] = useState(false);
  const [confirmText, setConfirmText] = useState("");

  useEffect(() => setName(me?.displayName ?? ""), [me?.displayName]);
  if (!me) return null;

  return (
    <Stack maw={640} w="100%" mx="auto">
      <Title order={1}>Account & privacy</Title>

      <Card padding="lg">
        <Stack>
          <Title order={3}>Username</Title>
          <Text size="sm" c="dimmed">
            {me.username ? (
              <>
                You are <b>@{me.username}</b>. Changing it frees the old one for others.
              </>
            ) : (
              "Pick a unique username so friends can find you."
            )}
          </Text>
          <UsernameForm
            current={me.username}
            onDone={() => notifications.show({ color: "green", message: "Username saved." })}
          />
        </Stack>
      </Card>

      <Card padding="lg">
        <form
          onSubmit={(e) => {
            e.preventDefault();
            update.mutate(name, {
              onSuccess: () => notifications.show({ color: "green", message: "Display name updated." }),
              onError: (err) => notifications.show({ color: "red", message: err.message }),
            });
          }}
        >
          <Stack>
            <Title order={3}>Profile</Title>
            <TextInput label="Display name" description="Shown in games and chat. It doesn't need to be unique." value={name} onChange={(e) => setName(e.currentTarget.value)} minLength={2} maxLength={24} required />
            <Text size="sm" c="dimmed">
              Signed in with: {me.providers.join(", ")}
              {me.email && ` · ${me.email}`}
            </Text>
            <Button type="submit" w="fit-content" loading={update.isPending} disabled={name.trim() === me.displayName}>
              Save
            </Button>
          </Stack>
        </form>
      </Card>

      <Card padding="lg">
        <Stack>
          <Title order={3}>Your data</Title>
          <Text size="sm">
            Download everything PlayHub stores about you as a JSON file. See the{" "}
            <Anchor component={Link} to="/privacy">
              Privacy Policy
            </Anchor>{" "}
            for details.
          </Text>
          <Button component="a" href="/api/me/export" variant="light" leftSection={<IconDownload size={18} />} w="fit-content">
            Download my data
          </Button>
        </Stack>
      </Card>

      <Card padding="lg" style={{ borderColor: "var(--mantine-color-red-4)" }}>
        <Stack>
          <Title order={3} c="red">
            Delete account
          </Title>
          <Text size="sm">
            Your name, email, avatar and sign-in links are erased immediately. Past games stay in other players' history as “Deleted player”.
          </Text>
          <Button color="red" variant="light" leftSection={<IconTrash size={18} />} w="fit-content" onClick={() => setConfirming(true)}>
            Delete my account
          </Button>
        </Stack>
      </Card>

      <Modal opened={confirming} onClose={() => setConfirming(false)} title="Delete your account?" centered>
        <Stack>
          <Alert color="red">This cannot be undone.</Alert>
          <TextInput label='Type "DELETE" to confirm' value={confirmText} onChange={(e) => setConfirmText(e.currentTarget.value)} />
          <Group justify="flex-end">
            <Button variant="default" onClick={() => setConfirming(false)}>
              Cancel
            </Button>
            <Button
              color="red"
              disabled={confirmText !== "DELETE"}
              loading={del.isPending}
              onClick={() => del.mutate(undefined, { onSuccess: () => navigate("/") })}
            >
              Delete forever
            </Button>
          </Group>
        </Stack>
      </Modal>
    </Stack>
  );
}
