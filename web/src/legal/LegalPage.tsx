import { Stack, Text, Title, TypographyStylesProvider } from "@mantine/core";
import type { ReactNode } from "react";
import { SITE } from "./site";

export function LegalPage({ title, children }: { title: string; children: ReactNode }) {
  return (
    <Stack maw={760} gap="xs">
      <Title order={1}>{title}</Title>
      <Text c="dimmed" size="sm">
        Last updated: {SITE.lastUpdated}
      </Text>
      <TypographyStylesProvider>{children}</TypographyStylesProvider>
    </Stack>
  );
}
