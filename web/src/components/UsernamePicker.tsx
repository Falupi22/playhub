import { Button, Loader, Modal, Stack, Text, TextInput } from "@mantine/core";
import { useDebouncedValue } from "@mantine/hooks";
import { IconAt, IconCheck, IconX } from "@tabler/icons-react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { ApiError, api } from "../api/http";
import { keys, useMe } from "../api/queries";
import { socialKeys } from "../api/social";

interface Availability {
  username: string;
  available: boolean;
  reason: string | null;
}

/** Same rules as the server (Usernames.cs), for instant feedback while typing. */
export function usernameProblem(raw: string): string | null {
  const u = raw.trim().replace(/^@+/, "").toLowerCase();
  if (/\s/.test(u)) return "No spaces: use one word, for example tal_f.";
  if (u.length > 0 && !/^[a-z0-9_]+$/.test(u)) return "Use only English letters, numbers and _.";
  if (u.length < 3 || u.length > 20) return "Use 3-20 characters.";
  if (/^[0-9_]+$/.test(u)) return "Include at least one letter.";
  return null;
}

/** Text field with a live "@name is available / already taken" check, and a button to claim it. */
export function UsernameForm({ current, onDone, submitLabel = "Save username" }: { current: string | null; onDone?: () => void; submitLabel?: string }) {
  const qc = useQueryClient();
  const [value, setValue] = useState(current ?? "");
  const wanted = value.trim().replace(/^@+/, "").toLowerCase();
  const [debounced] = useDebouncedValue(wanted, 350);
  const local = wanted.length > 0 ? usernameProblem(wanted) : null;
  const unchanged = wanted === (current ?? "");

  const check = useQuery({
    queryKey: ["username", debounced],
    queryFn: () => api<Availability>(`/api/usernames/${encodeURIComponent(debounced)}`),
    enabled: debounced.length > 0 && !usernameProblem(debounced) && debounced !== (current ?? ""),
    staleTime: 5_000,
  });

  const claim = useMutation({
    mutationFn: (username: string) => api<{ username: string }>("/api/me/username", { method: "PUT", json: { username } }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: keys.me });
      void qc.invalidateQueries({ queryKey: socialKeys.friends });
      onDone?.();
    },
  });

  const settled = check.data?.username === wanted && debounced === wanted;
  const serverError = claim.error instanceof ApiError ? (claim.error.fields.username?.[0] ?? claim.error.message) : null;
  const error = local ?? (settled && !check.data!.available ? check.data!.reason : null) ?? serverError;
  const ok = !local && !unchanged && settled && check.data!.available;

  return (
    <form
      onSubmit={(e) => {
        e.preventDefault();
        if (ok) claim.mutate(wanted);
      }}
    >
      <Stack gap="xs">
        <TextInput
          label="Username"
          description="One word: English letters, numbers and _. Friends find you with it."
          leftSection={<IconAt size={16} />}
          value={value}
          onChange={(e) => {
            setValue(e.currentTarget.value);
            claim.reset();
          }}
          maxLength={21}
          autoComplete="off"
          autoCapitalize="none"
          spellCheck={false}
          data-autofocus
          error={wanted.length > 0 ? error : null}
          rightSection={
            wanted.length === 0 || unchanged || local ? null : check.isFetching || !settled ? (
              <Loader size="xs" />
            ) : check.data!.available ? (
              <IconCheck size={16} color="var(--mantine-color-mint-6)" aria-label="Available" />
            ) : (
              <IconX size={16} color="var(--mantine-color-red-6)" aria-label="Not available" />
            )
          }
        />
        {ok && (
          <Text size="sm" c="mint.7">
            @{wanted} is available.
          </Text>
        )}
        <Button type="submit" loading={claim.isPending} disabled={!ok}>
          {submitLabel}
        </Button>
      </Stack>
    </form>
  );
}

/** Signed-in players without a username (new accounts and accounts from before usernames) must pick one first. */
export function UsernameGate() {
  const { data: me } = useMe();
  if (!me || me.username) return null;
  return (
    <Modal
      opened
      onClose={() => {}}
      withCloseButton={false}
      closeOnClickOutside={false}
      closeOnEscape={false}
      centered
      title={<Text fw={800}>Pick your @username</Text>}
    >
      <Stack>
        <Text size="sm" c="dimmed">
          Welcome, {me.displayName}! Choose a unique username so friends can find and invite you. You can change it later in your account.
        </Text>
        <UsernameForm current={null} submitLabel="Continue" />
      </Stack>
    </Modal>
  );
}
