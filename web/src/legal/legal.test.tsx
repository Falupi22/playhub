import { MantineProvider } from "@mantine/core";
import { cleanup, render } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it } from "vitest";
import { AccessibilityPage } from "./AccessibilityPage";
import { CookiesPage } from "./CookiesPage";
import { PrivacyPage } from "./PrivacyPage";
import { TermsPage } from "./TermsPage";
import { SITE } from "./site";

afterEach(cleanup);

const pages = { PrivacyPage, TermsPage, CookiesPage, AccessibilityPage };

describe("legal pages", () => {
  it.each(Object.entries(pages))("%s has no unfilled placeholders", (_name, Page) => {
    const { container } = render(
      <MantineProvider env="test">
        <MemoryRouter>
          <Page />
        </MemoryRouter>
      </MantineProvider>,
    );
    expect(container.textContent).not.toMatch(/\[[^\]]*(operator|country|your-domain|name \/ company)[^\]]*\]/i);
  });

  it("names the operator, contact and every outside service in the privacy policy", () => {
    const { container } = render(
      <MantineProvider env="test">
        <MemoryRouter>
          <PrivacyPage />
        </MemoryRouter>
      </MantineProvider>,
    );
    const text = container.textContent ?? "";
    for (const expected of [SITE.operator, SITE.contactEmail, "Railway", "Anthropic", "Resend", `at least ${SITE.minimumAge}`])
      expect(text).toContain(expected);
  });
});
