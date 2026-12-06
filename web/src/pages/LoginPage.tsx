import { Alert, Anchor, Button, Card, Center, Checkbox, Divider, Loader, Stack, Text, TextInput, Title } from "@mantine/core";
import { IconBrandGithub, IconBrandGoogle, IconBrandWindows, IconInfoCircle } from "@tabler/icons-react";
import { useState } from "react";
import { Link, Navigate, useSearchParams } from "react-router";
import { useDevLogin, useMe, useProviders } from "../api/queries";
import { SITE } from "../legal/site";

const ICONS: Record<string, React.ReactNode> = {
  google: <IconBrandGoogle size={18} />,
  microsoft: <IconBrandWindows size={18} />,
  github: <IconBrandGithub size={18} />,
};

const ERRORS: Record<string, string> = {
  banned: "This account has been banned. Contact the site administrator if you think this is a mistake.",
  deleted: "This account was deleted.",
  failed:
    "Sign-in did not complete. Please try again. If you opened PlayHub from inside another app (WhatsApp, Instagram…), open it in your browser instead.",
  cancelled: "Sign-in was cancelled. Pick an account whenever you're ready.",
};

/** Only same-site paths are allowed after sign-in. */
function safeReturnUrl(value: string | null) {
  return value && value.startsWith("/") && !value.startsWith("//") ? value : "/";
}

export function LoginPage() {
  const [params] = useSearchParams();
  const returnUrl = safeReturnUrl(params.get("returnUrl"));
  const error = params.get("error");
  const { data: me } = useMe();
  const { data: providers, isLoading } = useProviders();
  const devLogin = useDevLogin();
  const [name, setName] = useState("");
  const [asAdmin, setAsAdmin] = useState(false);

  if (me) return <Navigate to={returnUrl} replace />;

  return (
    <Center py={{ base: "md", sm: 60 }}>
      <Card w="100%" maw={420} padding="xl" shadow="md">
        <Stack>
          <div>
            <Title order={2}>Sign in</Title>
            <Text c="dimmed" size="sm">
              Use an account you already have. We only keep your name, email and avatar.
            </Text>
          </div>

          {error && (
            <Alert color="red" icon={<IconInfoCircle />}>
              {ERRORS[error] ?? ERRORS.failed}
            </Alert>
          )}

          {isLoading && <Loader mx="auto" />}

          {providers?.providers.map((p) => (
            <Button
              key={p.id}
              component="a"
              href={`/api/auth/login/${p.id}?returnUrl=${encodeURIComponent(returnUrl)}`}
              variant="default"
              size="md"
              leftSection={ICONS[p.id]}
            >
              Continue with {p.name}
            </Button>
          ))}

          {providers && providers.providers.length === 0 && !providers.devLogin && (
            <Alert color="yellow">No sign-in provider is configured on this server yet.</Alert>
          )}

          {providers?.devLogin && (
            <>
              <Divider label="Development sign-in" labelPosition="center" />
              <form
                onSubmit={(e) => {
                  e.preventDefault();
                  devLogin.mutate({ displayName: name, asAdmin });
                }}
              >
                <Stack gap="sm">
                  <TextInput label="Display name" value={name} onChange={(e) => setName(e.currentTarget.value)} required minLength={2} maxLength={24} />
                  <Checkbox label="Sign in as admin" checked={asAdmin} onChange={(e) => setAsAdmin(e.currentTarget.checked)} />
                  <Button type="submit" loading={devLogin.isPending}>
                    Dev sign-in
                  </Button>
                  {devLogin.error && <Text c="red" size="sm">{devLogin.error.message}</Text>}
                  <Text size="xs" c="dimmed">
                    Only available when the server runs in Development mode.
                  </Text>
                </Stack>
              </form>
            </>
          )}

          <Text size="xs" c="dimmed">
            By signing in you confirm you are {SITE.minimumAge} or older and agree to the{" "}
            <Anchor component={Link} to="/terms" size="xs">
              Terms
            </Anchor>{" "}
            and{" "}
            <Anchor component={Link} to="/privacy" size="xs">
              Privacy Policy
            </Anchor>
            .
          </Text>
        </Stack>
      </Card>
    </Center>
  );
}
