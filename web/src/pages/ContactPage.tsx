import { Alert, Anchor, Box, Button, Card, Grid, Stack, Text, TextInput, Textarea, Title } from "@mantine/core";
import { IconArrowUpRight, IconBrandGithub, IconCheck, IconMail } from "@tabler/icons-react";
import { useEffect, useState } from "react";
import { ApiError } from "../api/http";
import { useMe } from "../api/queries";
import { useSendContact } from "../api/social";
import { PORTFOLIO_CONTACT_URL, SITE } from "../legal/site";

export interface ContactFields {
  name: string;
  email: string;
  subject: string;
  message: string;
}

type Errors = Partial<Record<keyof ContactFields, string>>;

/** The same rules (and wording) as the server, so most mistakes are caught before sending. */
export function validateContact(f: ContactFields): Errors {
  const errors: Errors = {};
  const email = f.email.trim();
  if (f.name.trim().length < 2) errors.name = "Tell me your name.";
  if (email.length > 256 || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) errors.email = "Enter an email address I can reply to.";
  if (f.subject.trim().length < 2) errors.subject = "Add a subject.";
  const message = f.message.trim();
  if (message.length > 4000) errors.message = "Keep it under 4000 characters.";
  else if (message.length < 10) errors.message = "Write at least a sentence.";
  return errors;
}

/** Server validation errors come keyed by field name, sometimes capitalised. */
function serverErrors(error: unknown): Errors {
  if (!(error instanceof ApiError)) return {};
  const out: Errors = {};
  for (const [key, messages] of Object.entries(error.fields)) {
    const k = key.charAt(0).toLowerCase() + key.slice(1);
    if (k === "name" || k === "email" || k === "subject" || k === "message") out[k] = messages[0];
  }
  return out;
}

export function ContactPage() {
  const { data: me } = useMe();
  const send = useSendContact();
  const [form, setForm] = useState<ContactFields>({ name: "", email: "", subject: "", message: "" });
  const [website, setWebsite] = useState(""); // honeypot
  const [errors, setErrors] = useState<Errors>({});
  const [sent, setSent] = useState(false);

  // Signed-in players don't need to type who they are.
  useEffect(() => {
    if (!me) return;
    setForm((f) => ({ ...f, name: f.name || me.displayName, email: f.email || (me.email ?? "") }));
  }, [me]);

  const set = (k: keyof ContactFields) => (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => {
    const value = e.currentTarget.value;
    setForm((f) => ({ ...f, [k]: value }));
    setErrors((x) => ({ ...x, [k]: undefined }));
    setSent(false);
  };

  function submit() {
    const found = validateContact(form);
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    send.mutate(
      { ...form, website },
      {
        onSuccess: () => {
          setSent(true);
          setForm((f) => ({ ...f, subject: "", message: "" }));
        },
        onError: (e) => setErrors(serverErrors(e)),
      },
    );
  }

  // Field errors appear next to their fields; anything else (rate limit, server down) as one alert.
  const generalError = send.error && Object.keys(serverErrors(send.error)).length === 0 ? send.error : null;

  return (
    <Grid gutter={{ base: "lg", md: 48 }}>
      <Grid.Col span={{ base: 12, md: 5 }}>
        <Stack gap="md">
          <Title order={1} fz={{ base: 36, sm: 48 }} lh={1.05}>
            Say <span className="scribble">hello</span>.
          </Title>
          <Text c="dimmed" size="lg">
            Found a bug, have an idea for a game, or want to talk about the project? Send a note and I'll get back to you by email.
          </Text>
          <Stack gap={10} mt="sm">
            <Anchor href={PORTFOLIO_CONTACT_URL} target="_blank" rel="noreferrer" fw={600}>
              <IconArrowUpRight size={16} style={{ verticalAlign: "-3px" }} /> My portfolio and its contact page
            </Anchor>
            <Anchor href={SITE.githubUrl} target="_blank" rel="noreferrer" fw={600}>
              <IconBrandGithub size={16} style={{ verticalAlign: "-3px" }} /> GitHub
            </Anchor>
          </Stack>
          <Text size="xs" c="dimmed">
            Your message, name and email are stored so I can reply, and deleted after a year. See the privacy page for details.
          </Text>
        </Stack>
      </Grid.Col>
      <Grid.Col span={{ base: 12, md: 7 }}>
        <Card padding="xl">
          <form
            noValidate
            onSubmit={(e) => {
              e.preventDefault();
              submit();
            }}
          >
            <Stack>
              {sent && (
                <Alert color="mint" icon={<IconCheck />} title="Message sent" role="status">
                  Thanks! If it needs a reply, it'll come to the email you gave.
                </Alert>
              )}
              <Grid>
                <Grid.Col span={{ base: 12, sm: 6 }}>
                  <TextInput label="Name" value={form.name} onChange={set("name")} maxLength={64} withAsterisk error={errors.name} />
                </Grid.Col>
                <Grid.Col span={{ base: 12, sm: 6 }}>
                  <TextInput
                    label="Email"
                    type="email"
                    value={form.email}
                    onChange={set("email")}
                    maxLength={256}
                    withAsterisk
                    leftSection={<IconMail size={16} />}
                    error={errors.email}
                  />
                </Grid.Col>
              </Grid>
              <TextInput label="Subject" value={form.subject} onChange={set("subject")} maxLength={120} withAsterisk error={errors.subject} />
              <Textarea
                label="Message"
                value={form.message}
                onChange={set("message")}
                maxLength={4000}
                autosize
                minRows={6}
                withAsterisk
                error={errors.message}
                description={`${form.message.length}/4000`}
              />
              {/* Honeypot: hidden from people and screen readers, bots fill it in. */}
              <Box aria-hidden="true" style={{ position: "absolute", left: "-9999px", width: 1, height: 1, overflow: "hidden" }}>
                <label>
                  Website
                  <input tabIndex={-1} autoComplete="off" value={website} onChange={(e) => setWebsite(e.currentTarget.value)} />
                </label>
              </Box>
              {generalError && <Alert color="red">{generalError instanceof ApiError ? generalError.message : "Couldn't send. Try again later."}</Alert>}
              <Button type="submit" size="md" loading={send.isPending}>
                Send message
              </Button>
            </Stack>
          </form>
        </Card>
      </Grid.Col>
    </Grid>
  );
}
