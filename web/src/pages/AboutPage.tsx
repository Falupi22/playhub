import { Anchor, Badge, Card, Group, List, SimpleGrid, Stack, Table, Text, ThemeIcon, Title } from "@mantine/core";
import {
  IconAbc,
  IconBrain,
  IconCpu,
  IconDeviceGamepad2,
  IconFeather,
  IconLock,
  IconMessageCircle,
  IconQuestionMark,
  IconRobot,
  IconSchool,
  IconUsersGroup,
} from "@tabler/icons-react";
import { PORTFOLIO_CONTACT_URL, SITE } from "../legal/site";
import { Link } from "react-router";

const AI_USES = [
  {
    icon: IconAbc,
    title: "Bingo themes",
    text: "Type any theme and a language model writes the word list. Each new theme is generated once, saved, and reused. If the model is unavailable, or its list is too short, the game uses a theme from the built-in library.",
  },
  {
    icon: IconMessageCircle,
    title: "Bot personalities",
    text: "Every bot has a persona (Grumpy Gus, Zen Zoe, Astro Ann…). The model writes their short chat lines when a game starts, someone wins, a checker gets hit, or you mention them by name. Without the model they use ready-made lines.",
  },
  {
    icon: IconSchool,
    title: "Backgammon coach",
    text: "Ask the coach on your turn. The game engine finds the best play; the model only explains it in plain words. An explanation that doesn't match the engine's move is rejected and replaced by a template one.",
  },
  {
    icon: IconQuestionMark,
    title: "20 Questions host",
    text: "The server picks the secret from its own list; the model only answers yes, no, sometimes or can't say. Correct guesses are checked by the server, not the model, so it can't be talked into a win.",
  },
  {
    icon: IconFeather,
    title: "Story Duel writer and judge",
    text: "The model writes its own line each round, then judges every line without seeing names. Players' lines are passed as quoted data. If the judge is unavailable, the round's winner is drawn at random.",
  },
];

const NOT_AI = [
  ["Bot moves in every game", "Plain algorithms: minimax for 3×3 Tic Tac Toe, threat scoring on big boards, a position evaluator for Backgammon, reaction times for Bingo"],
  ["Dice, rules, scoring and the doubling cube", "The server's game engines; bots double and take from a win-chance estimate"],
  ["Bingo word calls and BINGO checks", "The server, using the saved word list"],
  ["Sign-in, bans, stats and leaderboards", "The server and the database; bot games never count"],
];

export function AboutPage() {
  return (
    <Stack maw={900} w="100%" mx="auto" gap="xl">
      <Stack gap="xs">
        <Title order={1}>About PlayHub</Title>
        <Text size="lg" c="dimmed">
          PlayHub is a small, real-time game site: Bingo, Tic Tac Toe, Backgammon, and two party games hosted by an AI, 20 Questions and Story
          Duel. Play in rooms with friends, your party or bots. It started as a rewrite of two hobby projects and grew into a playground for
          modern web development and practical AI. Made by{" "}
          <Anchor href={SITE.portfolioUrl} target="_blank" rel="noreferrer">
            Tal Frumkin
          </Anchor>
          ; questions and ideas are welcome on the <Anchor component={Link} to="/contact">contact page</Anchor> or through the{" "}
          <Anchor href={PORTFOLIO_CONTACT_URL} target="_blank" rel="noreferrer">
            portfolio
          </Anchor>
          .
        </Text>
      </Stack>

      <Stack gap="sm">
        <Title order={2}>How it works</Title>
        <SimpleGrid cols={{ base: 1, sm: 2 }} spacing="md">
          <Feature icon={IconDeviceGamepad2} title="Real time">
            Every move travels over a live connection (ASP.NET Core SignalR). The server owns the game state and checks every move, so
            nobody can cheat from the browser.
          </Feature>
          <Feature icon={IconLock} title="Accounts and privacy">
            Sign in with Google, Microsoft or GitHub. We store only what the site needs; you can download your data or delete your account
            at any time. See the <Anchor component={Link} to="/privacy">privacy policy</Anchor>.
          </Feature>
          <Feature icon={IconRobot} title="Bots">
            The room leader can add Easy, Medium or Hard bots. They are not trained models: they follow classic game-playing algorithms,
            which makes them fast, predictable and "not stupid".
          </Feature>
          <Feature icon={IconUsersGroup} title="Friends and parties">
            Add friends by name or email (they have to accept), chat privately, and keep a party together between games. Invite a friend or
            your whole party into a room with one click.
          </Feature>
          <Feature icon={IconCpu} title="Tech">
            React 19, TypeScript and Mantine in the browser; C# (.NET 8), SignalR and PostgreSQL on the server; Docker for deployment with
            nightly backups.
          </Feature>
        </SimpleGrid>
      </Stack>

      <Stack gap="sm">
        <Group gap="xs">
          <Title order={2}>How PlayHub uses AI</Title>
          <Badge variant="light" leftSection={<IconBrain size={12} />}>
            language model
          </Badge>
        </Group>
        <Text c="dimmed">
          In the classic games, AI is used only for words: lists, chat lines and explanations. It never decides a move, a roll or a result
          there, and each of those features has a non-AI fallback. The two party games are different: the AI is the host, answering questions
          and judging stories, so they need the model and are paused when it's off or over its spending cap.
        </Text>
        <SimpleGrid cols={{ base: 1, md: 3 }} spacing="md">
          {AI_USES.map((u) => (
            <Card key={u.title} padding="lg">
              <Stack gap="xs">
                <ThemeIcon size={40} radius="md" variant="light">
                  <u.icon size={22} />
                </ThemeIcon>
                <Text fw={700}>{u.title}</Text>
                <Text size="sm" c="dimmed">
                  {u.text}
                </Text>
              </Stack>
            </Card>
          ))}
        </SimpleGrid>

        <Title order={3} mt="sm">
          Which model?
        </Title>
        <Text>
          The model is a setting on the server. It can be a small open model running on our own machine through{" "}
          <Anchor href="https://ollama.com" target="_blank" rel="noreferrer">
            Ollama
          </Anchor>{" "}
          (currently Gemma), in which case nothing leaves the server, or Anthropic's Claude through its API.
        </Text>
        <List size="sm" spacing={4}>
          <List.Item>What the model sees: the Bingo theme you typed, a description of the game event, the bot's persona, and the text of a chat message that mentions a bot.</List.Item>
          <List.Item>What it never sees: your email, your account details, or other players' private cards.</List.Item>
          <List.Item>Your text is passed to the model as quoted data, never as instructions, and its replies are cleaned and shortened before anyone sees them.</List.Item>
          <List.Item>To keep costs and load down, AI themes are limited per player per hour and coach hints per few seconds.</List.Item>
          <List.Item>
            Every AI call is priced before it is sent and checked against a daily and a monthly spending cap. When a cap is reached the AI
            pauses and every feature keeps working with its non-AI fallback.
          </List.Item>
        </List>

        <Title order={3} mt="sm">
          A lab for learning about language models
        </Title>
        <Text>
          PlayHub doubles as a hands-on lab. Each AI request and answer is logged with its tokens, cost and response time, and you can rate
          answers with 👍/👎 (and flag Bingo words that don't fit). The admin has a test bench that sends the same 20 cases to a model and
          scores the answers automatically, so models and prompts can be compared, and an export of well-rated answers in the chat format
          that fine-tuning tools use.
        </Text>

        <Title order={3} mt="sm">
          What is not AI
        </Title>
        <Table withTableBorder striped>
          <Table.Thead>
            <Table.Tr>
              <Table.Th>Part</Table.Th>
              <Table.Th>Handled by</Table.Th>
            </Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            {NOT_AI.map(([part, by]) => (
              <Table.Tr key={part}>
                <Table.Td fw={600}>{part}</Table.Td>
                <Table.Td>{by}</Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      </Stack>
    </Stack>
  );
}

function Feature({ icon: Icon, title, children }: { icon: typeof IconBrain; title: string; children: React.ReactNode }) {
  return (
    <Group align="flex-start" wrap="nowrap">
      <ThemeIcon size={40} radius="md" variant="light">
        <Icon size={22} />
      </ThemeIcon>
      <div>
        <Text fw={700}>{title}</Text>
        <Text size="sm" c="dimmed">
          {children}
        </Text>
      </div>
    </Group>
  );
}
