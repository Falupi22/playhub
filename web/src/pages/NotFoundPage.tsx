import { Button, Stack, Text, Title } from "@mantine/core";
import { Link } from "react-router";

export function NotFoundPage() {
  return (
    <Stack align="center" py={80} gap="sm">
      <Title order={1}>404</Title>
      <Text c="dimmed">This page does not exist.</Text>
      <Button component={Link} to="/">
        Back home
      </Button>
    </Stack>
  );
}
