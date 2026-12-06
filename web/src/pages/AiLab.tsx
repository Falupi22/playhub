import {
  Alert,
  Anchor,
  Badge,
  Button,
  Card,
  Code,
  Drawer,
  Group,
  Pagination,
  Progress,
  Select,
  SimpleGrid,
  Stack,
  Table,
  Text,
  TextInput,
  Title,
} from "@mantine/core";
import { notifications } from "@mantine/notifications";
import { IconDownload, IconFlask, IconInfoCircle, IconThumbDown, IconThumbUp } from "@tabler/icons-react";
import { useState } from "react";
import {
  AI_FEATURES,
  AI_FEATURE_LABEL,
  type AiFeature,
  type AiOutcome,
  type InteractionFilter,
  exportUrl,
  useAiEvals,
  useAiInteraction,
  useAiInteractions,
  useAiSummary,
  useExportCounts,
  useStartEval,
} from "../api/ai";

const OUTCOME_COLOR: Record<AiOutcome, string> = {
  Ok: "teal",
  Rejected: "orange",
  Failed: "red",
  TimedOut: "red",
  Refused: "grape",
  OverBudget: "yellow",
  Throttled: "yellow",
};

const usd = (n: number) => (n === 0 ? "$0" : n < 0.01 ? `$${n.toFixed(5)}` : `$${n.toFixed(2)}`);

function BudgetMeter({ label, spent, cap }: { label: string; spent: number; cap: number }) {
  const pct = cap > 0 ? Math.min(100, (spent / cap) * 100) : 0;
  return (
    <Stack gap={4}>
      <Group justify="space-between">
        <Text size="sm" fw={600}>
          {label}
        </Text>
        <Text size="sm" c="dimmed">
          {usd(spent)} of {usd(cap)}
        </Text>
      </Group>
      <Progress value={pct} color={pct >= 90 ? "red" : pct >= 60 ? "yellow" : "teal"} aria-label={`${label}: ${pct.toFixed(0)}% used`} />
    </Stack>
  );
}

function Usage() {
  const { data } = useAiSummary();
  if (!data) return null;
  const paid = data.provider === "Anthropic";
  return (
    <Stack>
      <Card>
        <Stack gap="sm">
          <Group justify="space-between">
            <Group gap="xs">
              <Text fw={700}>Model</Text>
              <Code>{`${data.provider.toLowerCase()}:${data.model}`}</Code>
              {!data.enabled && <Badge color="gray">off</Badge>}
            </Group>
            <Text size="sm" c="dimmed">
              {data.budget.callsLastMinute} / {data.budget.maxCallsPerMinute} calls in the last minute
            </Text>
          </Group>
          {paid ? (
            <SimpleGrid cols={{ base: 1, sm: 2 }}>
              <BudgetMeter label="Today (UTC)" spent={data.budget.spentTodayUsd} cap={data.budget.dailyBudgetUsd} />
              <BudgetMeter label="This month" spent={data.budget.spentMonthUsd} cap={data.budget.monthlyBudgetUsd} />
            </SimpleGrid>
          ) : (
            <Text size="sm" c="dimmed">
              A local model costs nothing, so the spending caps don't apply. The per-minute limit still does.
            </Text>
          )}
        </Stack>
      </Card>
      <Card padding={0}>
        <Table.ScrollContainer minWidth={640}>
          <Table verticalSpacing="xs">
            <Table.Thead>
              <Table.Tr>
                <Table.Th>Feature (last {data.days} days)</Table.Th>
                <Table.Th>Calls</Table.Th>
                <Table.Th>Outcomes</Table.Th>
                <Table.Th>Avg. time</Table.Th>
                <Table.Th>Tokens in / out</Table.Th>
                <Table.Th>Cost</Table.Th>
                <Table.Th>Ratings</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {data.features.map((f) => (
                <Table.Tr key={f.feature}>
                  <Table.Td fw={600}>{AI_FEATURE_LABEL[f.feature]}</Table.Td>
                  <Table.Td>{f.calls}</Table.Td>
                  <Table.Td>
                    <Group gap={4}>
                      {Object.entries(f.outcomes).map(([o, n]) => (
                        <Badge key={o} size="xs" variant="light" color={OUTCOME_COLOR[o as AiOutcome]}>
                          {o} {n}
                        </Badge>
                      ))}
                    </Group>
                  </Table.Td>
                  <Table.Td>{(f.averageLatencyMs / 1000).toFixed(1)} s</Table.Td>
                  <Table.Td>
                    {f.inputTokens.toLocaleString()} / {f.outputTokens.toLocaleString()}
                  </Table.Td>
                  <Table.Td>{usd(f.costUsd)}</Table.Td>
                  <Table.Td>
                    <Group gap={8} wrap="nowrap">
                      <Group gap={2} wrap="nowrap">
                        <IconThumbUp size={14} aria-label="good" /> {f.thumbsUp}
                      </Group>
                      <Group gap={2} wrap="nowrap">
                        <IconThumbDown size={14} aria-label="not good" /> {f.thumbsDown}
                      </Group>
                    </Group>
                  </Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      </Card>
    </Stack>
  );
}

function InteractionDrawer({ id, onClose }: { id: string | null; onClose: () => void }) {
  const { data } = useAiInteraction(id);
  return (
    <Drawer opened={id !== null} onClose={onClose} position="right" size="lg" title="AI call">
      {data && (
        <Stack gap="sm">
          <Group gap="xs">
            <Badge>{AI_FEATURE_LABEL[data.feature]}</Badge>
            <Badge color={OUTCOME_COLOR[data.outcome]} variant="light">
              {data.outcome}
            </Badge>
            {data.score !== null && <Badge variant="outline">score {data.score.toFixed(2)}</Badge>}
          </Group>
          <Text size="sm" c="dimmed">
            {new Date(data.createdAt).toLocaleString()} · {data.provider}:{data.model} · {(data.latencyMs / 1000).toFixed(1)} s ·{" "}
            {data.inputTokens} in / {data.outputTokens} out · {usd(data.costUsd)}
            {data.roomCode && ` · room ${data.roomCode}`}
          </Text>
          {data.note && <Alert color="orange" p="xs">{data.note}</Alert>}
          <Title order={5}>System prompt</Title>
          <Code block>{data.systemPrompt}</Code>
          <Title order={5}>User turn</Title>
          <Code block>{data.userPrompt}</Code>
          <Title order={5}>Answer</Title>
          <Code block>{data.response ?? "(none)"}</Code>
          {data.feedback.length > 0 && (
            <>
              <Title order={5}>Ratings</Title>
              {data.feedback.map((f, i) => (
                <Text key={i} size="sm">
                  {f.positive ? "👍" : "👎"} {f.user ?? "deleted player"}
                  {f.flaggedWords?.length ? ` — doesn't fit: ${f.flaggedWords.join(", ")}` : ""}
                </Text>
              ))}
            </>
          )}
        </Stack>
      )}
    </Drawer>
  );
}

function Interactions({ evalRunId }: { evalRunId?: string }) {
  const [filter, setFilter] = useState<InteractionFilter>({ page: 1, evalRunId });
  const [open, setOpen] = useState<string | null>(null);
  const { data } = useAiInteractions({ ...filter, evalRunId });
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1;

  return (
    <Stack>
      {!evalRunId && (
        <Group>
          <Select
            label="Feature"
            placeholder="All"
            clearable
            data={AI_FEATURES.map((f) => ({ value: f, label: AI_FEATURE_LABEL[f] }))}
            value={filter.feature ?? null}
            onChange={(v) => setFilter((f) => ({ ...f, feature: (v as AiFeature) ?? undefined, page: 1 }))}
          />
          <Select
            label="Outcome"
            placeholder="All"
            clearable
            data={Object.keys(OUTCOME_COLOR)}
            value={filter.outcome ?? null}
            onChange={(v) => setFilter((f) => ({ ...f, outcome: (v as AiOutcome) ?? undefined, page: 1 }))}
          />
          <Select
            label="Rated"
            placeholder="Any"
            clearable
            data={[
              { value: "up", label: "👍 by someone" },
              { value: "down", label: "👎 by someone" },
            ]}
            value={filter.rating ?? null}
            onChange={(v) => setFilter((f) => ({ ...f, rating: (v as "up" | "down") ?? undefined, page: 1 }))}
          />
        </Group>
      )}
      <Card padding={0}>
        <Table.ScrollContainer minWidth={720}>
          <Table verticalSpacing="xs" highlightOnHover>
            <Table.Thead>
              <Table.Tr>
                <Table.Th>When</Table.Th>
                <Table.Th>Feature</Table.Th>
                <Table.Th>Outcome</Table.Th>
                {evalRunId && <Table.Th>Score</Table.Th>}
                <Table.Th>Answer</Table.Th>
                <Table.Th>Time</Table.Th>
                <Table.Th>Cost</Table.Th>
                {!evalRunId && <Table.Th>👍 / 👎</Table.Th>}
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {data?.items.map((r) => (
                <Table.Tr key={r.id} style={{ cursor: "pointer" }} onClick={() => setOpen(r.id)}>
                  <Table.Td>
                    <Anchor component="button" size="sm" onClick={() => setOpen(r.id)}>
                      {new Date(r.createdAt).toLocaleString([], { dateStyle: "short", timeStyle: "short" })}
                    </Anchor>
                  </Table.Td>
                  <Table.Td>{AI_FEATURE_LABEL[r.feature]}</Table.Td>
                  <Table.Td>
                    <Badge size="sm" variant="light" color={OUTCOME_COLOR[r.outcome]}>
                      {r.outcome}
                    </Badge>
                  </Table.Td>
                  {evalRunId && <Table.Td>{r.score?.toFixed(2) ?? "–"}</Table.Td>}
                  <Table.Td maw={340}>
                    <Text size="sm" lineClamp={2} style={{ overflowWrap: "anywhere" }}>
                      {r.preview ?? r.note ?? "–"}
                    </Text>
                    {evalRunId && r.note && (
                      <Text size="xs" c="dimmed">
                        {r.note}
                      </Text>
                    )}
                  </Table.Td>
                  <Table.Td>{(r.latencyMs / 1000).toFixed(1)} s</Table.Td>
                  <Table.Td>{usd(r.costUsd)}</Table.Td>
                  {!evalRunId && (
                    <Table.Td>
                      {r.up} / {r.down}
                    </Table.Td>
                  )}
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      </Card>
      {data && data.total === 0 && (
        <Text c="dimmed" size="sm">
          No AI calls yet.
        </Text>
      )}
      {pages > 1 && <Pagination total={pages} value={filter.page} onChange={(page) => setFilter((f) => ({ ...f, page }))} />}
      <InteractionDrawer id={open} onClose={() => setOpen(null)} />
    </Stack>
  );
}

function TestBench() {
  const { data: runs } = useAiEvals();
  const start = useStartEval();
  const [model, setModel] = useState("");
  const [note, setNote] = useState("");
  const [selected, setSelected] = useState<string | null>(null);
  const running = runs?.some((r) => r.status === "Running");

  return (
    <Stack>
      <Alert color="plum" icon={<IconInfoCircle />}>
        The test bench sends the same 20 cases to the model every time: 8 Bingo themes (2 in Hebrew), 6 Backgammon positions for
        the coach and 6 bot chat moments, including one prompt-injection attempt. Each answer gets an automatic score; a case
        passes at 0.75. Compare runs after changing the model or a prompt. Runs count toward the spending cap.
      </Alert>
      <Card>
        <Group align="flex-end">
          <TextInput
            label="Model"
            description="Empty = the configured model"
            placeholder="e.g. claude-sonnet-5-5 or gemma4:e4b"
            value={model}
            onChange={(e) => setModel(e.currentTarget.value)}
            maxLength={64}
          />
          <TextInput
            label="Note"
            description="What changed in this run"
            value={note}
            onChange={(e) => setNote(e.currentTarget.value)}
            maxLength={200}
            style={{ flex: 1 }}
          />
          <Button
            leftSection={<IconFlask size={16} />}
            loading={start.isPending}
            disabled={running}
            onClick={() =>
              start.mutate(
                { model: model.trim() || undefined, note: note.trim() || undefined },
                {
                  onSuccess: ({ id }) => setSelected(id),
                  onError: (e) => notifications.show({ color: "red", message: e.message }),
                },
              )
            }
          >
            {running ? "Running…" : "Run test bench"}
          </Button>
        </Group>
      </Card>
      <Card padding={0}>
        <Table.ScrollContainer minWidth={640}>
          <Table verticalSpacing="xs" highlightOnHover>
            <Table.Thead>
              <Table.Tr>
                <Table.Th>Started</Table.Th>
                <Table.Th>Model</Table.Th>
                <Table.Th>Passed</Table.Th>
                <Table.Th>Avg. score</Table.Th>
                <Table.Th>Avg. time</Table.Th>
                <Table.Th>Cost</Table.Th>
                <Table.Th>Note</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {runs?.map((r) => (
                <Table.Tr
                  key={r.id}
                  style={{ cursor: "pointer" }}
                  bg={selected === r.id ? "var(--mantine-color-brass-light)" : undefined}
                  onClick={() => setSelected(r.id)}
                >
                  <Table.Td>
                    <Anchor component="button" size="sm" onClick={() => setSelected(r.id)}>
                      {new Date(r.startedAt).toLocaleString([], { dateStyle: "short", timeStyle: "short" })}
                    </Anchor>
                  </Table.Td>
                  <Table.Td>
                    <Code>{r.model}</Code>
                  </Table.Td>
                  <Table.Td>
                    {r.status === "Running" ? (
                      <Group gap={6} wrap="nowrap">
                        <Progress value={(r.done / r.cases) * 100} w={80} aria-label="Progress" />
                        <Text size="xs">
                          {r.done}/{r.cases}
                        </Text>
                      </Group>
                    ) : r.status === "Failed" ? (
                      <Badge color="red">failed</Badge>
                    ) : (
                      <Text fw={700} c={r.passed === r.cases ? "teal" : undefined}>
                        {r.passed} / {r.cases}
                      </Text>
                    )}
                  </Table.Td>
                  <Table.Td>{r.status === "Running" ? "–" : r.averageScore.toFixed(2)}</Table.Td>
                  <Table.Td>{r.status === "Running" ? "–" : `${(r.averageLatencyMs / 1000).toFixed(1)} s`}</Table.Td>
                  <Table.Td>{usd(r.costUsd)}</Table.Td>
                  <Table.Td>{r.note}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      </Card>
      {selected && (
        <>
          <Title order={4}>Cases in the selected run</Title>
          <Interactions key={selected} evalRunId={selected} />
        </>
      )}
    </Stack>
  );
}

/** A download link that is disabled (with a reason) when the file would be empty. */
function DownloadButton({ href, count, label }: { href: string; count: number; label: string }) {
  if (count === 0)
    return (
      <Button size="xs" variant="light" disabled leftSection={<IconDownload size={14} />} title="Nothing to download yet">
        {label} (0)
      </Button>
    );
  return (
    <Button size="xs" component="a" href={href} variant="light" leftSection={<IconDownload size={14} />}>
      {label} ({count})
    </Button>
  );
}

function Export() {
  const counts = useExportCounts();
  const total = (counts.data ?? []).reduce((n, c) => n + c.all, 0);
  return (
    <Card>
      <Stack gap="xs">
        <Text>
          Download successful AI answers as training data for fine-tuning: one JSON line per example with the system prompt, the
          user turn and the model's answer (the chat format most fine-tuning tools read), plus the ratings. Test-bench runs are not
          included.
        </Text>
        <Table verticalSpacing={6}>
          <Table.Tbody>
            {AI_FEATURES.map((f) => {
              const c = counts.data?.find((x) => x.feature === f) ?? { all: 0, up: 0 };
              return (
                <Table.Tr key={f}>
                  <Table.Td>
                    <Text size="sm" fw={600}>
                      {AI_FEATURE_LABEL[f]}
                    </Text>
                    <Text size="xs" c="dimmed">
                      {c.all} {c.all === 1 ? "answer" : "answers"} · {c.up} rated 👍
                    </Text>
                  </Table.Td>
                  <Table.Td>
                    <Group gap="xs" justify="flex-end" wrap="nowrap">
                      <DownloadButton href={exportUrl(f)} count={c.all} label="All" />
                      <DownloadButton href={exportUrl(f, "up")} count={c.up} label="Rated 👍" />
                    </Group>
                  </Table.Td>
                </Table.Tr>
              );
            })}
          </Table.Tbody>
        </Table>
        <Group>
          <DownloadButton href={exportUrl()} count={total} label="Everything" />
        </Group>
        <Text size="xs" c="dimmed">
          "Rated 👍" means more thumbs up than down. The export can include players' chat text; keep the file private.
        </Text>
      </Stack>
    </Card>
  );
}

export function AiLab() {
  return (
    <Stack gap="xl">
      <Usage />
      <Stack gap="sm">
        <Title order={3}>Test bench</Title>
        <TestBench />
      </Stack>
      <Stack gap="sm">
        <Title order={3}>AI call log</Title>
        <Interactions />
      </Stack>
      <Stack gap="sm">
        <Title order={3}>Training data</Title>
        <Export />
      </Stack>
    </Stack>
  );
}
