import { Alert, Anchor, Button, Card, Center, Checkbox, Divider, Loader, PasswordInput, SegmentedControl, Stack, Text, TextInput, Title } from "@mantine/core";
import { useDebouncedValue } from "@mantine/hooks";
import { IconBrandGithub, IconBrandGoogle, IconBrandWindows, IconInfoCircle } from "@tabler/icons-react";
import { useState } from "react";
import { Link, Navigate, useSearchParams } from "react-router";
import { ApiError } from "../api/http";
import { useDevLogin, useMe, usePasswordSignIn, useProviders, useUsernameAvailable } from "../api/queries";
import { usernameProblem } from "../components/UsernamePicker";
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

/** Sign in, or create an account, with a one-word @username and a password. */
function PasswordForm() {
  const [mode, setMode] = useState<"signin" | "signup">("signin");
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [displayName, setDisplayName] = useState("");
  const submit = usePasswordSignIn();
  const cleaned = username.trim().replace(/^@/, "").toLowerCase();
  const typedProblem = mode === "signup" && username.trim().length > 0 ? usernameProblem(username) : null;
  const [debounced] = useDebouncedValue(cleaned, 350);
  const availability = useUsernameAvailable(debounced, mode === "signup" && !usernameProblem(debounced));
  const fields = submit.error instanceof ApiError ? submit.error.fields : {};
  const nameError =
    fields.username?.[0] ??
    typedProblem ??
    (mode === "signup" && debounced === cleaned && availability.data && !availability.data.available ? availability.data.reason : null);
  const passwordError = fields.password?.[0];
  const generalError = submit.error && !fields.username && !fields.password ? submit.error.message : null;

  return (
    <form
      onSubmit={(e) => {
        e.preventDefault();
        submit.mutate({ mode, username: cleaned, password, displayName: displayName.trim() || undefined });
      }}
    >
      <Stack gap="sm">
        <SegmentedControl
          fullWidth
          value={mode}
          onChange={(v) => {
            setMode(v as "signin" | "signup");
            submit.reset();
          }}
          data={[
            { value: "signin", label: "Sign in" },
            { value: "signup", label: "Create account" },
          ]}
        />
        <TextInput
          label="Username"
          leftSection="@"
          value={username}
          onChange={(e) => setUsername(e.currentTarget.value)}
          error={nameError}
          description={mode === "signup" ? "One word: letters, numbers and _ (3-20). Friends find you by it." : undefined}
          autoComplete="username"
          autoCapitalize="none"
          spellCheck={false}
          required
        />
        {mode === "signup" && (
          <TextInput
            label="Display name (optional)"
            value={displayName}
            onChange={(e) => setDisplayName(e.currentTarget.value)}
            maxLength={24}
            description="Shown in games and chat. Defaults to your username."
          />
        )}
        <PasswordInput
          label="Password"
          value={password}
          onChange={(e) => setPassword(e.currentTarget.value)}
          error={passwordError}
          description={mode === "signup" ? "At least 8 characters. There's no email reset, so keep it somewhere safe." : undefined}
          autoComplete={mode === "signup" ? "new-password" : "current-password"}
          required
        />
        <Button type="submit" loading={submit.isPending}>
          {mode === "signup" ? "Create account" : "Sign in"}
        </Button>
        {generalError && (
          <Text c="red" size="sm" role="alert">
            {generalError}
          </Text>
        )}
      </Stack>
    </form>
  );
}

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
              Use an account you already have, or a username and password.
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

          {providers?.password && (
            <>
              {providers.providers.length > 0 && <Divider label="or with a username" labelPosition="center" />}
              <PasswordForm />
            </>
          )}

          {providers && providers.providers.length === 0 && !providers.devLogin && !providers.password && (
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
